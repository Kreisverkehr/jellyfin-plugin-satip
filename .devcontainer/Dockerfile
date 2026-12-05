FROM mcr.microsoft.com/devcontainers/base:bookworm

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ffmpeg \
        libfontconfig1 \
        libfreetype6 \
        libicu72 \
        libsqlite3-0 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/jellyfin \
    && chown vscode:vscode /var/lib/jellyfin