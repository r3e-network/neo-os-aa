# Offline Witness-First formal model runner. Installing tools is a build-time
# operation; checking the model itself requires no network or external core checkout.
FROM ubuntu:24.04

ENV DEBIAN_FRONTEND=noninteractive
RUN apt-get update \
    && apt-get install -y --no-install-recommends coq python3 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /work
ENTRYPOINT ["python3", "formal/verify.py"]
