FROM ubuntu:24.04

ARG BUILD_ID=unrecorded
ARG PROTOCOL_VERSION=unrecorded
ARG SURFACE_FINGERPRINT=unrecorded
ARG REGISTRY_FINGERPRINT=unrecorded
ARG CONTENT_HASH=unrecorded

LABEL org.opencontainers.image.title="Tarsiege Dedicated Server" \
      org.opencontainers.image.version="${BUILD_ID}" \
      io.tarsiege.protocol-version="${PROTOCOL_VERSION}" \
      io.tarsiege.surface-fingerprint="${SURFACE_FINGERPRINT}" \
      io.tarsiege.registry-fingerprint="${REGISTRY_FINGERPRINT}" \
      io.tarsiege.content-hash="${CONTENT_HASH}"

ENV DEBIAN_FRONTEND=noninteractive

# This is the shipping headless image, not Tools/docker/linux-player.Dockerfile's
# Xvfb-capable test harness. A dedicated-server build must not need graphics/audio.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
       ca-certificates libatomic1 libgcc-s1 libstdc++6 \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd --system --gid 10001 tarsiege \
    && useradd --system --uid 10001 --gid tarsiege --home /nonexistent \
       --shell /usr/sbin/nologin tarsiege

WORKDIR /opt/tarsiege
COPY --chown=tarsiege:tarsiege server/ ./
RUN test -x ./LetGravityWaitServer

USER 10001:10001
EXPOSE 7979/udp
ENTRYPOINT ["/opt/tarsiege/LetGravityWaitServer", "-batchmode", "-nographics", "-role", "server", "-listen", "0.0.0.0"]
