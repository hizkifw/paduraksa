# syntax=docker/dockerfile:1.28
# Experimental server-side hybrid key exchange for HTTP/3. Supply a local Paduraksa image built from this checkout.
ARG BASE_IMAGE=paduraksa:local
FROM mcr.microsoft.com/dotnet/aspnet:10.0-resolute@sha256:624589046f9171f87f3976dedc1467a3d1ae34898cf3fbe7056e7164b86271eb AS transport
RUN apt-get update && apt-get install -y --no-install-recommends cmake ninja-build g++ libssl-dev
ADD --checksum=sha256:9ebc4eeca8556cf2a4ea45584abaf6db4b776bb57572ed975cb7065e2f3635e3 https://codeload.github.com/microsoft/msquic/tar.gz/refs/tags/v2.6.5 /tmp/msquic.tar.gz
WORKDIR /src
RUN tar xzf /tmp/msquic.tar.gz --strip-components=1
# Leave client key shares unchanged. Servers inherit the shipped OpenSSL group policy.
RUN set -eux; \
    grep -Fqx '    SSL_set1_groups_list(TlsContext->Ssl, "secp256r1:x25519");' src/platform/tls_openssl.c; \
    sed -i '/^    SSL_set1_groups_list(TlsContext->Ssl, "secp256r1:x25519");$/c\    if (!Config->IsServer) { SSL_set1_groups_list(TlsContext->Ssl, "secp256r1:x25519"); }' src/platform/tls_openssl.c; \
    cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release -DQUIC_TLS_LIB=openssl -DQUIC_USE_EXTERNAL_OPENSSL=ON -DBUILD_SHARED_LIBS=ON; \
    cmake --build build --target msquic --parallel 3; \
    cp -L build/bin/Release/libmsquic.so.2 /tmp/libmsquic.so.2
FROM ${BASE_IMAGE}
COPY --from=transport /tmp/libmsquic.so.2 /app/libmsquic.so.2
COPY --from=transport /src/LICENSE /app/msquic-LICENSE
