import hashlib
import os
import re
import secrets
import sqlite3
from typing import Annotated

from fastapi import APIRouter, Depends, HTTPException, Request, Response
from pydantic import BaseModel, ConfigDict, Field

from .store import audit, connection, now, uid

router = APIRouter(prefix="/api")
TTL = 14 * 24 * 3600


class Input(BaseModel):
    model_config = ConfigDict(extra="forbid", str_strip_whitespace=False)


class Login(Input):
    email: str = Field(min_length=3, max_length=254)
    password: str = Field(min_length=1, max_length=256)


class Register(Login):
    password: str = Field(min_length=10, max_length=256)
    display_name: str = Field(default="", max_length=80)


class Name(Input):
    display_name: str = Field(min_length=1, max_length=80, pattern=r"\S")


class PasswordChange(Input):
    current_password: str = Field(min_length=1, max_length=256)
    new_password: str = Field(min_length=10, max_length=256)


def password_hash(password, salt):
    return hashlib.scrypt(
        password.encode(), salt=salt, n=32768, r=8, p=1, maxmem=64 * 1024 * 1024
    ).hex()


def encode(password):
    salt = secrets.token_bytes(16)
    return salt.hex() + "." + password_hash(password, salt)


def verify(password, encoded):
    salt, expected = encoded.split(".")
    return secrets.compare_digest(
        password_hash(password, bytes.fromhex(salt)), expected
    )


def token_hash(token):
    return hashlib.sha256(token.encode()).hexdigest()


def credential(request):
    header = request.headers.get("authorization")
    if header:
        scheme, _, token = header.partition(" ")
        return token if scheme.lower() == "bearer" else ""
    return request.cookies.get("twin_session", "")


def authenticated(request: Request):
    with connection() as db:
        row = db.execute(
            "SELECT user_id FROM sessions WHERE hash=? AND expires>?",
            (token_hash(credential(request)), now()),
        ).fetchone()
    if not row:
        raise HTTPException(401, "Sign in to continue")
    return row[0]


User = Annotated[str, Depends(authenticated)]


def limit(scope, ceiling, seconds):
    # Persist counts across both multiple API processes and restarts.
    stamp = now()
    bucket = (stamp // seconds) * seconds
    with connection(True) as db:
        db.execute("DELETE FROM limits WHERE bucket<?", (stamp - 86400,))
        db.execute(
            "INSERT INTO limits VALUES(?,?,1) ON CONFLICT(scope,bucket) DO UPDATE SET count=count+1",
            (scope, bucket),
        )
        count = db.execute(
            "SELECT count FROM limits WHERE scope=? AND bucket=?", (scope, bucket)
        ).fetchone()[0]
    if count > ceiling:
        raise HTTPException(
            429,
            "Request limit reached",
            headers={"Retry-After": str(bucket + seconds - stamp)},
        )


def auth_limit(request, email):
    limit("auth-ip:" + (request.client.host if request.client else "local"), 60, 600)
    limit("auth-user:" + token_hash(email), 15, 600)


def public_user(db, user):
    return dict(
        db.execute(
            "SELECT id,email,display_name,created_at FROM users WHERE id=?", (user,)
        ).fetchone()
    )


def session(db, user, response):
    token = secrets.token_urlsafe(40)
    db.execute("DELETE FROM sessions WHERE expires<=?", (now(),))
    db.execute(
        "INSERT INTO sessions VALUES(?,?,?)", (token_hash(token), user, now() + TTL)
    )
    secure = os.getenv("TWIN_COOKIE_SECURE", "0").lower() in ("1", "true")
    response.set_cookie(
        "twin_session",
        token,
        max_age=TTL,
        httponly=True,
        secure=secure,
        samesite="strict",
        path="/",
    )
    return {"token": token, "user": public_user(db, user)}


@router.post("/auth/register", status_code=201)
def register(data: Register, request: Request, response: Response):
    email = data.email.strip().casefold()
    if not re.fullmatch(r"[^@\s]+@[^@\s]+\.[^@\s]+", email):
        raise HTTPException(422, "Enter a valid email address")
    auth_limit(request, email)
    password = encode(data.password)
    with connection(True) as db:
        user = uid()
        try:
            db.execute(
                "INSERT INTO users VALUES(?,?,?,?,?)",
                (
                    user,
                    email,
                    data.display_name.strip() or email.split("@")[0],
                    password,
                    now(),
                ),
            )
        except sqlite3.IntegrityError:
            raise HTTPException(409, "Email is already registered") from None
        db.execute("INSERT INTO worlds(user_id,id) VALUES(?,?)", (user, uid()))
        audit(db, user, "account.register", user)
        return session(db, user, response)


@router.post("/auth/login")
def login(data: Login, request: Request, response: Response):
    email = data.email.strip().casefold()
    auth_limit(request, email)
    with connection() as db:
        row = db.execute(
            "SELECT id,password FROM users WHERE email=?", (email,)
        ).fetchone()
    stored = row["password"] if row else "00" * 16 + "." + "00" * 64
    if not verify(data.password, stored) or not row:
        raise HTTPException(401, "Email or password is incorrect")
    with connection(True) as db:
        if not db.execute(
            "SELECT 1 FROM users WHERE id=? AND password=?", (row["id"], stored)
        ).fetchone():
            raise HTTPException(401, "Sign in again")
        audit(db, row["id"], "account.login", row["id"])
        return session(db, row["id"], response)


@router.post("/auth/logout")
def logout(request: Request, response: Response, user: User):
    with connection(True) as db:
        db.execute(
            "DELETE FROM sessions WHERE hash=?", (token_hash(credential(request)),)
        )
    response.delete_cookie("twin_session", path="/")
    return {"ok": True}


@router.get("/me")
def me(user: User):
    with connection() as db:
        return public_user(db, user)


@router.patch("/me")
def rename(data: Name, user: User):
    with connection(True) as db:
        db.execute(
            "UPDATE users SET display_name=? WHERE id=?",
            (data.display_name.strip(), user),
        )
        return public_user(db, user)


@router.post("/me/password")
def password_change(data: PasswordChange, user: User, response: Response):
    limit("password:" + user, 10, 600)
    with connection() as db:
        old = db.execute("SELECT password FROM users WHERE id=?", (user,)).fetchone()[0]
    if not verify(data.current_password, old):
        raise HTTPException(403, "Current password is incorrect")
    new = encode(data.new_password)
    with connection(True) as db:
        if not db.execute(
            "UPDATE users SET password=? WHERE id=? AND password=?", (new, user, old)
        ).rowcount:
            raise HTTPException(409, "Account changed; sign in again")
        db.execute("DELETE FROM sessions WHERE user_id=?", (user,))
        audit(db, user, "account.password", user)
        return session(db, user, response)
