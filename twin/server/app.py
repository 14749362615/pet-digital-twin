import json
import logging
import time
from contextlib import asynccontextmanager
from pathlib import Path
from urllib.parse import urlsplit

from fastapi import FastAPI, HTTPException
from fastapi.responses import JSONResponse
from fastapi.staticfiles import StaticFiles
from starlette.datastructures import Headers, MutableHeaders
from starlette.concurrency import run_in_threadpool

from . import accounts, assets, jobs, pets, world
from .store import connection, initialize, uid

ROOT = Path(__file__).resolve().parents[2]
log = logging.getLogger("uvicorn.error")


@asynccontextmanager
async def lifespan(app):
    initialize()
    yield


class RequestPolicy:
    """Bound request bodies before multipart buffering. Keep private responses private."""

    def __init__(self, app):
        self.app = app

    async def __call__(self, scope, receive, send):
        if scope["type"] != "http" or not scope["path"].startswith("/api/"):
            return await self.app(scope, receive, send)
        headers = Headers(scope=scope)
        request_id = uid()
        start = time.monotonic()

        async def send_response(message):
            if message["type"] == "http.response.start":
                out = MutableHeaders(scope=message)
                out["Cache-Control"] = "private, no-store"
                out["X-Content-Type-Options"] = "nosniff"
                out["X-Request-ID"] = request_id
                if message["status"] >= 400:
                    log.info(
                        json.dumps(
                            {
                                "event": "api.response",
                                "request_id": request_id,
                                "method": scope["method"],
                                "status": message["status"],
                                "ms": round((time.monotonic() - start) * 1000),
                            }
                        )
                    )
            await send(message)

        async def deny(status, text):
            await JSONResponse({"detail": text}, status_code=status)(
                scope, receive, send_response
            )

        if scope["path"] != "/api/health":
            remote = scope.get("client") or ("local", 0)
            try:
                await run_in_threadpool(accounts.limit, "http:" + remote[0], 600, 60)
            except HTTPException as exc:
                return await JSONResponse(
                    {"detail": exc.detail},
                    status_code=exc.status_code,
                    headers=exc.headers,
                )(scope, receive, send_response)
        if scope["method"] in ("POST", "PUT", "PATCH", "DELETE"):
            origin = headers.get("origin")
            try:
                origin_host = urlsplit(origin).netloc.lower() if origin else None
            except ValueError:
                return await deny(403, "Invalid request origin")
            if (
                origin_host is not None
                and origin_host != headers.get("host", "").lower()
            ) or headers.get("sec-fetch-site") == "cross-site":
                return await deny(403, "Cross-origin write request")
            multipart = (
                headers.get("content-type", "")
                .lower()
                .startswith("multipart/form-data")
            )
            maximum = 25 * 1024 * 1024 if multipart else 256 * 1024
            if headers.get("content-length"):
                try:
                    length = int(headers["content-length"])
                except ValueError:
                    return await deny(400, "Invalid body length")
                if length < 0 or length > maximum:
                    return await deny(413, "Request body exceeds limit")
            # Bound chunked requests before handing the stream to a parser. ASGI reads
            # are replayed in their original chunks, including the last empty event.
            buffered = []
            total = 0
            while True:
                message = await receive()
                if message["type"] == "http.disconnect":
                    return
                total += len(message.get("body", b""))
                if total > maximum:
                    return await deny(413, "Request body exceeds limit")
                buffered.append(message)
                if not message.get("more_body", False):
                    break
            messages = iter(buffered)

            async def replay():
                try:
                    return next(messages)
                except StopIteration:
                    return await receive()

            return await self.app(scope, replay, send_response)
        await self.app(scope, receive, send_response)


app = FastAPI(
    title="栖野 · Animal Digital Twin",
    version="0.1.0",
    lifespan=lifespan,
    docs_url="/api/docs",
    openapi_url="/api/openapi.json",
    redoc_url=None,
)
app.add_middleware(RequestPolicy)
for module in (accounts, pets, jobs, assets, world):
    app.include_router(module.router)


@app.get("/api/health")
def health():
    with connection() as db:
        db.execute("SELECT id FROM users LIMIT 1").fetchone()
        schema = db.execute("PRAGMA user_version").fetchone()[0]
    return {"status": "ok", "schema": schema}


@app.api_route(
    "/api/{rest:path}",
    methods=["GET", "POST", "DELETE", "PUT", "PATCH"],
    include_in_schema=False,
)
def unknown(rest: str):
    raise HTTPException(404, "Resource not found")


if (ROOT / "resources" / "samples").is_dir():
    app.mount(
        "/examples",
        StaticFiles(directory=ROOT / "resources" / "samples"),
        name="public-examples",
    )
if (ROOT / "apps" / "web").is_dir():
    app.mount(
        "/", StaticFiles(directory=ROOT / "apps" / "web", html=True), name="studio"
    )
