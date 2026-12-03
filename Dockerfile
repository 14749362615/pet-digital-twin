FROM python:3.12.13-slim
ARG UV_VERSION=0.11.0
RUN pip install --no-cache-dir "uv==${UV_VERSION}" && groupadd -g 12000 habitat && useradd -u 12000 -g habitat -m habitat
WORKDIR /app
ENV UV_LINK_MODE=copy PYTHONUNBUFFERED=1 PYTHONDONTWRITEBYTECODE=1 TWIN_DATA_DIR=/data
COPY pyproject.toml uv.lock .python-version ./
RUN uv sync --frozen --no-dev --no-install-project && mkdir /data && chown habitat:habitat /data
COPY twin ./twin
COPY resources ./resources
COPY apps/web ./apps/web
COPY scripts ./scripts
ENV PATH="/app/.venv/bin:${PATH}"
USER habitat
EXPOSE 8000
CMD ["uvicorn","twin.server.app:app","--host","0.0.0.0","--port","8000","--no-server-header"]

