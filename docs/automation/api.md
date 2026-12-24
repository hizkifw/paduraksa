# The REST API

The REST API can do everything the dashboard can, with the same permissions and audit trail. It is at `/api/v1` on the admin port and described by an OpenAPI 3.1 document.

- [API reference](api-reference.md): every operation, rendered from the document this version ships.
- `https://<admin host>:9443/api/docs` on your own instance (an interactive reference), and `/api/v1/openapi.json` (the document).
- `GET /api/v1/version` names the product version, the API version (`v1`) and, for a container build, the commit.

## Authentication

A script authenticates with an **API token**: `Authorization: Bearer pdk_...`. Create one under **Settings**, **API tokens**.

![The create-token drawer: a name, an expiry and the scopes.](../assets/token-create.png)

- A token has a name, an optional expiry and **scopes**: permission names such as `config:read`. The drawer offers *Read-only*, *All you can* and *None* as starting points.
- A token never exceeds its owner. Its effective permissions are the intersection of its scopes and the owner's **current** permissions, checked on every use, so demoting the owner shrinks the token too.
- The secret is shown once, and Paduraksa stores only a hash. A disabled, revoked or expired token stops working at once. You can re-enable a disabled token. Revocation is permanent.
- A token records when it was last used, so the token list can show it. Nothing else changes on a read.
- **A token cannot manage tokens or sessions.** Every `tokens` and `sessions` endpoint answers a token with `403`, so a leaked token cannot extend its own life.
- A token's `pdk_` prefix and checksum let secret scanners find a leaked token.

| Scope | Allows |
|---|---|
| `config:read`, `config:write` | Read or change hosts, routes, upstreams, profiles, rate limits, access lists, rules, sign-in providers, settings, drafts, revisions, import and rollback |
| `server:write` | Change [server settings](../guide/server-settings.md) together with `config:write`, including through an import, rollback or draft |
| `certificates:read`, `certificates:write` | The certificate inventory; add, issue, renew and delete certificates |
| `providers:read`, `providers:write` | ACME accounts, DNS providers and notification channels (never their secrets) |
| `users:read`, `users:write` | List users and roles; create, change and delete users |
| `tokens:own`, `tokens:all` | Your own tokens; every user's tokens |
| `sessions:all` | Every user's sessions |
| `audit:read` | The audit log |
| `vault:manage` | Secrets in the vault: store, replace, delete, never read |
| `simulate` | The request simulator |
| `logs:read` | The log files and the live tail |
| `metrics:read` | Counters, analytics, the honeypot's sessions and the Prometheus endpoint. Every role holds it |
| `backup:create` | A full backup. The Owner only |

Every role can read config, certificates, providers and metrics, and manage its own tokens from a browser session. The additional permissions depend on the role.

- **Owner** holds everything. Only the Owner holds `users:write`, `vault:manage`, `tokens:all`, `sessions:all` and `backup:create`.
- **Admin** can change config, server settings, certificates and providers, read users, audit and logs, and run simulations.
- **Operator** can change config and certificates and run simulations.
- **Viewer** can run simulations.
- **Auditor** can read audit and logs.

A browser session (the dashboard's cookie) also works, and every unsafe request must then send an `Origin` header. A token needs none.

## Trust the admin certificate

The admin port's certificate is signed by Paduraksa's local CA. Give `curl` the root:

```sh
# Fetch the root once. -k skips verification, so check the fingerprint (below) first
curl -k -o root.pem https://paduraksa.lan:9443/api/v1/ca/root.pem

# Call the API, trusting that root
curl --cacert root.pem -H "Authorization: Bearer $TOKEN" https://paduraksa.lan:9443/api/v1/hosts
```

Before you trust a root fetched with `-k`, check its fingerprint against `GET /api/v1/ca` or the Local CA page.

## Conventions

- **Paths** are kebab-case and collections are plural: `/api/v1/rate-limit-policies/{id}`. An action on an object is `POST /{collection}/{id}/{verb}`, such as `/certificates/{id}/renew`.
- **JSON** members are camelCase. IDs are typed strings (`host_...`, `ups_...`, `rte_...`). Times are ISO 8601 in UTC. Enums are strings.
- **Statuses.** A create is a `POST` to the collection and returns `201`. A change is a `PUT` (replace) or `PATCH` and returns `200`. A delete returns `204`.
- **Errors** are RFC 9457 problem details (`application/problem+json`) with a `traceId` and a stable dotted `code` such as `host.name.duplicate`. A validation failure is `422` with an `errors` list of `{ path, code, message }`.

### IDs for config objects

When creating a config object such as a host or upstream, supply an `id`: the type's prefix, an underscore, then 22 base-62 characters (`^host_[0-9A-Za-z]{22}$`). Use a time-ordered ID, such as a UUIDv7 written in base 62 (the digits `0-9A-Za-z`, in that order). This script makes one:

```python
import os, sys, time
ALPHABET = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"

def new_id(prefix):
    ms = int(time.time() * 1000)
    n = (ms << 80) | (0x7 << 76) | ((int.from_bytes(os.urandom(2)) & 0xFFF) << 64) | (0b10 << 62) | (int.from_bytes(os.urandom(8)) & ((1 << 62) - 1))
    digits = ""
    while n:
        n, r = divmod(n, 62)
        digits = ALPHABET[r] + digits
    return f"{prefix}_{digits.rjust(22, '0')}"

print(new_id(sys.argv[1]))   # python3 new-id.py host  ->  host_034wzZoNpxm3a53aJxIOBE
```

To describe the config without minting IDs, use [YAML import](../operating/export-import.md), which matches an object without an `id` by name or creates it.

### Pagination

Every collection answers `{ "items": [...], "nextCursor": "..." }` and takes `limit` (1 to 200, default 50) and `cursor` (the opaque value the previous page gave). `nextCursor` is `null` on the last page.

- Config and provider collections are ascending by ID.
- History (revisions, audit, notification history) is newest first.
- The exceptions are the log files (a directory listing), the recent access log (a bounded snapshot with `limit` up to 1000 and no cursor) and the upstreams' live health.

```sh
# The first 50 hosts
curl --cacert root.pem -H "Authorization: Bearer $TOKEN" "https://paduraksa.lan:9443/api/v1/hosts?limit=50"
```

### Changing config: `If-Match`, `dryRun` and `message`

Config objects (hosts, routes, upstreams, profiles, rate limits, access lists, rule sets, sign-in providers, the settings) carry a `version`.

- A `GET` answers with `ETag: "<version>"`. A change or delete sends it back in `If-Match`, as one quoted tag. A create needs none.
    - Without the tag, the answer is `428`.
    - A stale tag gives `412`, and the problem's `conflict` shows the current state.
    - A malformed tag, a list or `*` gives `400`.
- A route belongs to its host: changing or deleting a route takes the host's version in `If-Match`.
- `POST /revisions/{id}/rollback` requires the latest revision's ID, the `ETag` from `GET /config`. For `POST /config/import`, that header is optional. Supply it to pin the import to the revision you reviewed.
- `?dryRun=true` runs the whole command and returns the plan (`status: "dryRun"`, the warnings and the changes) without committing.
- `?message=` is the revision's note, up to 1000 characters.
- `?force=true` overrides the lock-out guard for the admin host.
- If a change was stored but could not go live, the answer is `500` with `code: config.publishFailed`, the stored `revision` and, for a versioned object, the new `ETag`. The previous config continues to serve until a successful publish or restart.
- Certificates, ACME accounts, DNS providers, notification channels, users and tokens carry no version, so a change overwrites and the last write wins.

A successful config update returns `status`, `warnings` and `changes`.

- `unchanged` means the config already matches, including on a dry run. No revision is created.
- `dryRun` describes a proposed change.
- `committed` includes the stored `revision`, the `publish` outcome and the new `version` where applicable. Check `publish.status` to distinguish `published` (live) from `pending` (still waiting). Check the audit log for a later publish failure.

### Example: a service behind a host

```sh
# The API address, the auth header, and a new ID for each object
A=https://paduraksa.lan:9443/api/v1
H="Authorization: Bearer $TOKEN"
UPS=$(python3 new-id.py ups); DST=$(python3 new-id.py dst); HOST=$(python3 new-id.py host); RTE=$(python3 new-id.py rte)

# Create the upstream
curl --cacert root.pem -H "$H" -H 'Content-Type: application/json' -X POST "$A/upstreams" -d "{
  \"id\": \"$UPS\", \"name\": \"jellyfin\",
  \"destinations\": [{ \"id\": \"$DST\", \"address\": \"http://jellyfin:8096\" }]
}"

# The host, with one route sending / to that upstream
BODY="{
  \"id\": \"$HOST\", \"names\": [\"jellyfin.example.com\"],
  \"routes\": [{ \"id\": \"$RTE\", \"upstreamId\": \"$UPS\", \"match\": \"prefix\", \"path\": \"/\" }]
}"

# See the plan without committing
curl --cacert root.pem -H "$H" -H 'Content-Type: application/json' -X POST "$A/hosts?dryRun=true" -d "$BODY"

# Commit it, with a note for History
curl --cacert root.pem -H "$H" -H 'Content-Type: application/json' -X POST "$A/hosts?message=add+jellyfin" -d "$BODY"
```

To change it later, read it, send it back with the version:

```sh
# Read it. The response carries ETag: "2"
curl --cacert root.pem -D - -H "$H" "$A/hosts/$HOST" -o host.json

# Edit host.json, then send it back with that version
curl --cacert root.pem -H "$H" -H 'If-Match: "2"' -H 'Content-Type: application/json' -X PUT "$A/hosts/$HOST" -d @host.json
```

### Request bodies

JSON bodies are limited to 64 KiB by default (`Paduraksa__Admin__MaxRequestBodyBytes`). A certificate upload and a config import have their own limits. Bodies are strict, and an unknown member is an error.

### Drafts

API tokens share their owner's [dashboard draft](../guide/hosts-and-routes.md#drafts). Even reading a draft requires `config:write`.

1. Find the open draft with `GET /drafts`. If there is none, open one with `POST /drafts`.
2. Add entries with `POST /drafts/{id}/entries`. Inspect the resulting config with `GET /drafts/{id}/config`.
3. Review with `POST /drafts/{id}/review`. Check the entries, changes and warnings together.
4. Send the review response's quoted `ETag` in `If-Match` on `POST /drafts/{id}/apply`. The draft's numeric version alone is insufficient.

A blocked entry prevents the whole apply (`409`). A stale review gives `412 draft.changedSinceReview` with a fresh review to confirm. Unrelated edits can leave the review valid. An expired draft returns `410` until cleanup removes it.

## Streams and files

- `GET /api/v1/logs/tail` streams requests as they end as Server-Sent Events. For example, `curl -N -H "$H" "$A/logs/tail?statusClass=5xx&backlog=50"` follows server errors.
- `GET /api/v1/logs/{name}` downloads a log file, and `POST /api/v1/backup` makes a [backup](../operating/backups.md).
- `GET /metrics` (the same as `/api/v1/metrics`) is the Prometheus text format: see [Metrics](../guide/observability.md#metrics).
