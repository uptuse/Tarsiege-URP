FROM ubuntu:24.04

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates \
        libasound2t64 \
        libgl1 \
        libglib2.0-0t64 \
        libgtk-3-0t64 \
        libnss3 \
        libpulse0 \
        libx11-6 \
        libxcursor1 \
        libxext6 \
        libxi6 \
        libxinerama1 \
        libxrandr2 \
        libxss1 \
        xauth \
        xvfb \
    && rm -rf /var/lib/apt/lists/*
