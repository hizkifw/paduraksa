# TLS and certificates

Paduraksa serves a certificate per name (SNI) on 443. Certificates and the accounts and providers behind them live under **TLS** in the dashboard.

Certificates are not part of the config. A change to one applies at once, with no review sheet or draft, and creates no revision.

## How a host gets its certificate

Each host has a **Certificate** setting:

| Setting | Meaning |
|---|---|
| Automatic (the default) | For each name, the best usable certificate that covers it |
| A specific certificate | That certificate for every name of the host |
| None | No HTTPS for this host, so it cannot force HTTPS |

- A certificate covers a name if it lists the name or the wildcard of its parent. `*.example.com` covers `www.example.com`, not `example.com` or `a.b.example.com`.
- The best match prefers an exact name over a wildcard, then the certificate that expires last.
- A host with only IP-address names is served with the **default certificate**.
- The **default certificate** (Global defaults) is served when the SNI matches no host, and for names no certificate covers. If none is set, those handshakes are rejected.

If no valid certificate covers a name, the review warns about it and the Hosts list shows it as degraded. That never stops the config from loading. Paduraksa refuses a change that binds a host to a certificate that is missing, expired or pending.

The **Certificates** page lists every certificate with its source, status, a colour-coded countdown (amber inside 30 days, red inside 7), the hosts that use it and its issuer. A row opens the detail: names, validity, fingerprint, chain and, for ACME, the account, challenge, order state and next renewal.

## ACME (Let's Encrypt and others)

Paduraksa has its own ACME client (RFC 8555), so the account key stays in the vault.

### 1. An ACME account

Add one under **ACME accounts**. Pick a CA:

| CA | Notes |
|---|---|
| Let's Encrypt | Free and trusted everywhere. Rate-limited, so try staging first |
| Let's Encrypt (staging) | Generous limits. The certificates are not trusted by browsers |
| ZeroSSL | Needs an EAB key from your ZeroSSL account |
| Google Trust Services | Needs an EAB key from Google Cloud |
| Any other | An `https://` directory URL |

- A contact email is optional, and you must agree to the CA's terms.
- EAB (external account binding) is a key ID and an HMAC key the CA gives you. The vault stores them and never shows them again.
- Deactivating an account cannot be undone.

### 2. Request a certificate

**Certificates**, **Add certificate**, **From an ACME CA**: the hostnames, the account, the challenge, a name and the key type (ECDSA P-256 by default, or P-384, RSA 2048 or RSA 3072).

| Challenge | How it works | Limits |
|---|---|---|
| HTTP-01 | The CA fetches a token from port 80 of each name. Paduraksa answers it before anything else | Port 80 must be reachable from the internet. No wildcards |
| DNS-01 | A TXT record is published through your DNS provider | Wildcards work, and no port needs to be reachable. An IP address needs HTTP-01 |

HTTP-01 notes:

- Paduraksa answers the challenge only on plain HTTP, for a token it has published, regardless of which hosts exist. Any other request under `/.well-known/acme-challenge/` falls through to the host, so an upstream that runs its own ACME client keeps working.
- Behind a firewall or Cloudflare's orange cloud, the CA's validation must still reach port 80. See [Behind Cloudflare](cloudflare.md#origin-lockdown).

Live progress shows each step: order, authorizations, challenge published, DNS propagation (DNS-01 only), validated, finalized, issued. After a failure it shows the CA's message and the retry time, with **Retry now**.

### Renewal

Paduraksa renews every ACME certificate automatically:

- If the CA offers a renewal window (ARI), it renews inside that window.
- Otherwise it renews when a third of the lifetime remains. For a 90-day certificate, that is about 30 days before the end.
- After a failure it retries with a growing delay and honours the CA's `Retry-After`. **Retry now** and **Renew now** skip the wait.
- It resumes unfinished orders after a restart.
- `Paduraksa__Acme__Enabled=false` pauses all of this. You can still request and renew by hand.

Expiry notices cover every certificate regardless of its source: 30, 14, 7 and 1 days before expiry. See [notifications](observability.md#notifications).

## DNS-01 providers

Add a provider under **DNS providers**: Cloudflare or deSEC, a label and an API token. The form names the one host the token is sent to (`api.cloudflare.com` or `desec.io`). The vault stores the token, never shows it again and never sends it anywhere else. **Test** checks it.

- **Cloudflare:** use a scoped API token with DNS edit on the zone. **Test** only reads, so a token that can read but not edit passes it and fails at the first issuance.
- **deSEC:** a token for the domain.

### Propagation check

Before the CA validates, Paduraksa asks the zone's own name servers until they return the TXT record. If the check cannot run, it waits a fixed 30 seconds instead. If the check times out and no server holds the record, the attempt fails without asking the CA, because a failed validation counts against the CA's limits.

The check can be switched off, and the wait changed, under Settings, Server, Integrations, ACME ([Server settings](server-settings.md)) or with `Paduraksa__Acme__DnsPropagationDelay`. The check's timings and resolvers are environment settings, `Paduraksa__Acme__DnsPropagation__*`: see [Server settings](../operating/settings.md#acme-and-dns-01).

### CNAME delegation

If `_acme-challenge.example.com` is a CNAME to a name in another zone, Paduraksa follows it (up to 8 names deep) and publishes the TXT record at the end of the chain.

- The provider's credential must reach the target's zone.
- It keeps your main zone's DNS credentials out of the proxy.
- Turning the propagation check off also turns CNAME following off.
- It has no setting of its own.

## Uploaded certificates

**Add certificate**, **Upload**:

- a PEM chain and a PKCS#8 private key, in one file or two; or
- a PFX with an optional password.

The file is capped at 1 MiB. Paduraksa refuses weak keys, a CA certificate in place of a leaf, and a key that does not match, and gives the reason.

Upload a Cloudflare Origin CA certificate (which only Cloudflare trusts) or one from your own CA.

## Self-signed certificates

**Add certificate**, **Self-signed**: names, a label, validity (365 days by default, up to 825) and a key type. Browsers do not trust it, so it suits a service reached by pinned fingerprint or a device you control.

## The local CA

The local CA is a root Paduraksa keeps in the vault to issue certificates for names a public CA cannot validate: `nas.lan`, `app.home.arpa`, a bare IP. The admin port's certificate comes from it.

- **Create it** from **Local CA**. Issuing the first local-CA certificate also creates it if none exists.
- **Issue leaves** from **Add certificate**, **From the local CA**: 90 days by default, up to 397.

### Trust the root

A device accepts the local CA's certificates only after you install its root. The Local CA page (and the Certificates page) offers the root as PEM and as `.crt` (DER), with its fingerprint and install steps for Windows, macOS, Linux, Firefox and phones. The same files are available without signing in:

```sh
curl -k -o paduraksa.crt https://<host>:9443/api/v1/ca/root.pem      # PEM
curl -k -o paduraksa-root.crt https://<host>:9443/api/v1/ca/root.crt # DER, for Android and iOS
curl -k https://<host>:9443/api/v1/ca                                # fingerprint, subject, validity
```

These endpoints serve only the current root. On Linux, `update-ca-certificates` reads PEM: save `root.pem` with a `.crt` name.

### Limit what the root may issue for (name constraints)

A root is **unlimited by default**: it may issue for any name, so a device that trusts it trusts it for every site. Limiting it is safer.

- When you create or rotate the root, switch on **Limit what this root may issue for** and choose names.
- A device that trusts the root then accepts its certificates only for a listed domain (and everything under it), network or address.
- The dialog suggests private-use domains (`home.arpa`, `lan`, `local`, `internal`, `home` and others), private networks (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16` and others), the admin certificate's names and the names the CA already issued for.
- A limited root always keeps the admin certificate's names, so a rotation cannot lock you out of the admin port.
- A root's constraints cannot be edited. To change them, rotate the root.

### Rotate the root

**Rotate the root** creates a new root and destroys the old root's private key in the same step. Use it if the old key may have leaked, or to change the constraints.

- The admin port's certificate is re-issued from the new root at once.
- The old root stays listed as *retiring* and downloadable. Certificates it signed keep serving, so devices that have not installed the new root yet keep working.
- **Re-issue** replaces those leaves under the same IDs from the new root. A leaf whose names the new constraints do not permit stays as it is and is listed.
- **Retire** deletes an old root. Paduraksa refuses it while a certificate the root signed is still in use.
- The root lasts 10 years and nothing renews it, so rotate it before then.

### The admin certificate

The admin port's certificate is a local-CA leaf that Paduraksa manages. You cannot delete it or bind a host to it.

- It covers `localhost`, the loopback addresses, the machine's host name, and `Paduraksa__Listen__AdminBind` if that is a specific address.
- Add names with `Paduraksa__Admin__CertificateNames`, a comma-separated list or indexed keys.
- Paduraksa renews it when its names change or a third of its life is left.

## Key exchange

The Docker image supports **hybrid post-quantum key exchange** for TLS 1.3 over TCP. Each hybrid group combines classical elliptic-curve key exchange with ML-KEM. This protects session key establishment. Your certificate and its signature algorithm stay the same.

| Connection to Paduraksa | Key exchange in the Docker image |
|---|---|
| HTTP/1.1 or HTTP/2 over TLS 1.3, including the admin port | `X25519MLKEM768` or `SecP384r1MLKEM1024` with compatible clients. Classical groups remain available. |
| HTTP/1.1 or HTTP/2 over TLS 1.2 | Classical only |
| HTTP/3 over QUIC | Classical only, even though QUIC uses TLS 1.3 |

**Why HTTP/3 differs.** The image uses OpenSSL 3.5 with [the shipped group list](../../deploy/openssl.cnf) for TCP. Its QUIC stack, `libmsquic` 2.6.5, uses a separate TLS implementation. Neither hybrid group works in the standard QUIC build. A client offering a hybrid and X25519 can connect over HTTP/3 with X25519. A client offering only those hybrid groups cannot complete that QUIC handshake.

The [experimental HTTP/3 image](../../deploy/hybrid-h3/README.md) enables both hybrid groups for incoming QUIC connections. It builds a modified MsQuic against system OpenSSL. In loopback tests, losing either of the first two client datagrams caused handshake timeouts with both hybrids. Keep this build for testing.

To keep a host on TCP, turn off **HTTP/3** under the host's TLS settings. Clients can still negotiate classical groups over TCP, so this does not enforce post-quantum key exchange. The OpenSSL group list applies process-wide, including outgoing TLS over TCP. For a native installation, see [Bare metal](../operating/bare-metal.md#post-quantum-key-exchange).

**Check the negotiated group.** With [OpenSSL 3.5 or later](https://docs.openssl.org/3.5/man1/openssl-s_client/), replace `example.com` with a host served directly by Paduraksa. If a CDN terminates TLS, the result describes the CDN's connection to you.

```sh
openssl s_client -connect example.com:443 -servername example.com -tls1_3 -alpn h2 -groups X25519MLKEM768:X25519 </dev/null
openssl s_client -connect example.com:443 -servername example.com -quic -alpn h3 -groups X25519MLKEM768:X25519 </dev/null
```

The first command should show `Negotiated TLS1.3 group: X25519MLKEM768`. With HTTP/3 enabled and UDP 443 reachable, the second should show `ALPN protocol: h3` and `Peer Temp Key: X25519`. To check the other hybrid, replace `X25519MLKEM768` with `SecP384r1MLKEM1024` in both commands.

## HTTP/3

443/**udp** is HTTP/3. Map it one to one, like the TCP ports.

- If UDP is missing or firewalled, browsers fall back to HTTP/2 over 443/tcp.
- The image installs `libmsquic` and logs `HTTP/3 is on: QUIC on UDP 443 ...` at startup. If the log says HTTP/3 is off, the package did not load. On bare metal, install it yourself: see [Bare metal](../operating/bare-metal.md).
- Behind a port translation, set `Paduraksa__Listen__PublicHttpsPort` to the port clients use, because `Alt-Svc` and the HTTP to HTTPS redirect advertise it. Do not remap the container's own ports.
- A host can turn HTTP/3 off (**HTTP/3** under TLS in its settings). A host with Authenticated Origin Pulls never serves it, because Cloudflare does not connect to origins over QUIC.
- `Paduraksa__Listen__Http3=false` turns HTTP/3 off for every host.
- There is no PROXY protocol on QUIC.
