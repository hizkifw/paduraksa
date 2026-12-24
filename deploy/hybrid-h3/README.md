# Experimental hybrid key exchange for HTTP/3

This Docker overlay enables inbound HTTP/3 with X25519MLKEM768 and SecP384r1MLKEM1024. Clients can still use classical groups. Certificate signatures are unchanged.

From the repository root, build both images for the same architecture and run the loopback check with Docker and Python 3.

```sh
docker build -t paduraksa:local .
docker build -t paduraksa:hybrid-h3 deploy/hybrid-h3
deploy/hybrid-h3/check.sh paduraksa:hybrid-h3
```

Use `--build-arg BASE_IMAGE=...` on the second build to select another local build of this checkout. The check sets up a temporary instance with a self-signed certificate and disposable data. It checks the server's selected group and ALPN over both TCP and QUIC, including offers with two key shares. The standard image should fail the four hybrid HTTP/3 checks.

## How it works

The overlay builds MsQuic 2.6.5 against the image's system OpenSSL 3.5 and installs the shared library beside the application. It removes the [hard-coded group list](https://github.com/microsoft/msquic/blob/v2.6.5/src/platform/tls_openssl.c#L2477-L2487) only for servers. Incoming QUIC connections then use [the same OpenSSL policy as TCP](../openssl.cnf). Outgoing QUIC connections keep MsQuic's classical group list.

Use this for interoperability testing. Larger hybrid key shares can split the ClientHello across UDP datagrams. Upstream documents issues in its packet-loss tests. Check the clients, MTUs and network conditions you use before relying on this build. This is a custom native library, so rebuild and recheck the overlay when updating MsQuic or the base image. To revert, run the original base image with the same configuration.

## Known limitation

In a Linux amd64 loopback test with Go 1.26.4 and quic-go v0.67.0, both hybrid groups returned HTTP/3 200 responses. A UDP relay dropped one datagram per fresh connection. Dropping the first or second client datagram caused a handshake timeout with either hybrid. Dropping the first or second server datagram still allowed the request to complete. X25519 succeeded in all four cases. The test isolates a compatibility problem in this setup and does not establish which endpoint is responsible.

The included OpenSSL check verifies negotiation on a reliable path. It does not simulate loss or send HTTP requests.
