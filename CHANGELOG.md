# Changelog

What changed in the design and the code, newest first. Before the first release, each entry was a revision of the design document (`docs/PLAN.md`), named **Plan r*N*** so it can't be mistaken for a release, and kept as it was written with only the formatting tidied. Releases are named by version (`v0.1.0`).

Section numbers written as `(§7.4)` in the entries below refer to the numbering of the design document before it was split into `docs/PLAN.md` and `docs/design/`. This is where those sections live now:

| Old section | Now |
|---|---|
| 0, 1, 2 | `docs/PLAN.md` (goals, solution layout, development rules) |
| 3, 3.1 | `docs/design/hosting.md` |
| 4, 5, 6 | `docs/design/config.md` (identity tables of 5.2: `docs/design/identity.md`) |
| 7.1, 7.2, 7.5, 7.7 | `docs/design/hot-path.md` |
| 7.3 | `docs/design/waf.md` |
| 7.4 | `docs/design/observability.md` |
| 7.6 | `docs/design/cloudflare.md` |
| 8, 9 | `docs/design/vault-and-certificates.md` |
| 10 | `docs/design/identity.md` |
| 11 | `docs/design/admin-surfaces.md` |
| 12 | `docs/design/dashboard.md` |
| 13, 14 | `docs/design/milestones.md` (summary in `docs/PLAN.md`) |
| 15 | `docs/design/testing.md` |
| 16 | `docs/design/deployment.md` |
| 17 | `docs/PLAN.md` (open questions) |

## Unreleased

## v0.2.0 (2026-12-24)

### Upgrade notes

- Back up before upgrading. The first start adds two tables for honeypot recording. To roll back, restore your pre-upgrade backup with the previous image.
- Sticky sessions get a new cookie per upstream. The first request to each pool may land on a different destination. Check the primary URL of pools using First alphabetical.
- The Docker image offers hybrid post-quantum key exchange over TCP. HTTP/3 still uses classical key exchange. No certificate replacement is required.

### Fixes

- Updated YamlDotNet to 18.1.2 for GHSA-r5w3-c3gf-w53h.
- Fixed failover ordering by upstream URL, per-pool sticky cookies, absolute redirects on prefix-stripping routes and stale health after disabling checks. Existing sticky sessions get a new cookie on their first request to each pool.
- Kept notification digests together across retries and preserved each new delivery's retry budget. Delayed ACME registration now respects certificate deletion.
- Fixed a race that could leave the notification queue depth stale when a worker finished during a recount.
- Fixed stale draft reviews, validation of duplicate destinations and cancellation during cleanup after a config commit.
- Weekly and monthly analytics include the first UTC hour after detailed data expires.

### Features and other changes

- **Honeypot:** a per-host trap for crawlers that ignore robots.txt or probe for weak spots. It only observes; nothing it records refuses or slows a client. See `docs/design/waf.md` "Honeypot".
  - **Ways in:** a managed robots.txt adds `Disallow: <prefix>` to every group, and a rule set's new `honeypot` action answers a matching request with a landing page that leads into the trap. On a host without a trap the action is a 403.
  - **The site:** a blog with no end, derived from a per-host key and the URL, so it keeps no state. Posts, categories, tags, authors, pagination, a sitemap, a feed and SVG images, in English-like gibberish. Every link carries its kind in its token (normal, nofollow, ugc, sponsored, hidden, in a comment, script-only, beacon, sitemap- or feed-only, on a noindex page, image), so a request shows which link a crawler followed. A share of pages sits behind a proof-of-work challenge of the trap's own. Each visitor gets a canary phrase in the text.
  - **Recording:** sessions per host, client IP and user agent, with the link kinds followed, depth, JS, images, challenge outcomes and whether robots.txt was read first; each request with its path. Full client IPs are kept, 30 days, at most 100k sessions and 1M requests. `GET /api/v1/honeypot/summary`, `/sessions`, `/sessions/{id}` and `/sessions/{id}/requests` (`metrics:read`).
  - **Dashboard:** a Honeypot section in host settings, profiles and defaults; the action in the rule-set editor; Analytics, Security, Honeypot with the behaviour of each session and its request timeline.
  - **Limits:** `Paduraksa:Honeypot:MaxConcurrent` (16) caps pages generated at once; above it the trap answers 503. Requests outside the trap still allocate 0 B.
  - **Under a flood:** the recorder folds hits into sessions as they arrive, so session counts stay exact (every request served in a 28,000 pages-a-second run was counted), and a session keeps rows for its first 10,000 requests, so recording doesn't slow serving. The drawer says how many of a session's requests are kept.
- **TLS:** hybrid post-quantum key exchange over TCP. The image moves to Ubuntu 26.04 (OpenSSL 3.5), which negotiates `X25519MLKEM768` by default, and installs `deploy/openssl.cnf` as its system OpenSSL configuration to offer `SecP384r1MLKEM1024` as well. HTTP/3 is not covered: libmsquic carries its own TLS library, which has no ML-KEM. libmsquic moves to 2.6.5 from Microsoft's Ubuntu 26.04 feed, which is signed with Microsoft's 2025 key. Bare metal: see `docs/operating/bare-metal.md`.
- **Dashboard:** the live tiles (Overview, Security overview) draw the last hour behind the figure, filling the tile with a fading area. Hovering the chart shows the hovered step's value and time in the figure's place.
- **Security overview:** the admin host's access list no longer shows as turned off on its route while the internal admin listener is up.
- **Dashboard:** the password-strength meters on setup, My account and the backup page show their bar again. A delete refused because the object is in use reads "Used by 2 hosts and 1 route. Pick another ... first.", and every count on the dashboard pairs its number and noun the same way.
- **Code:** about 5,800 fewer lines in `src` and `tests` (shared list pages, pickers and drawer parts in the dashboard, one CRUD mapping for the config collections in the admin API, generic merges and checks in the config layer, shared test helpers), with behaviour unchanged. Soak results store `facts.json` without indentation.
- **Packages:** the typed IDs are two NuGet packages of their own, `Paduraksa.TypedIds` (the runtime, with the `[TypedId]` source generator inside; net10.0 and net8.0) and `Paduraksa.TypedIds.EntityFrameworkCore` (the model convention and Int64 seeding; net10.0). A `typedids-v*` tag releases them and a `proxyprotocol-v*` tag the PROXY protocol packages; each family has its own version. Stored IDs, columns and JSON are unchanged. The EF Core package needs EF Core 10.0.0 or later.
- **Fuzzing:** a `typed-id` target checks the typed ID parser and formatter against an independent reading of the format, for each ID kind, as chars and as UTF-8. `scripts/fuzz.sh` takes `--jobs N` (one target on N cores) and `--nice N`.
- **Typed IDs:** base62 encoding writes two digits at a time from a table, about twice as fast (a Guid in 25 ns instead of 47). `UuidV7Generator` takes its random bits from a per-thread buffer instead of one CSPRNG call per ID (42 ns instead of 340); `UuidV4Generator` still calls it once per ID, because its bits are the secret. Output is unchanged. `TypedIdBenchmarks` measures the codec and the generators against the BCL's `Guid`.
- **Typed IDs, EF Core:** `AddTypedIdConventions(o => o.GuidColumns = TypedIdGuidColumns.Native)` stores UUID IDs in the provider's own Guid column (`uuid` on PostgreSQL, where UUIDv7 IDs keep their time order). The default stays 16-byte binary, so Paduraksa's schema is unchanged. A round trip on PostgreSQL in Docker tests it, and CI requires it (`PADURAKSA_REQUIRE=...,postgres`).
- **Tests:** about 145 tests that guarded no behaviour are gone (copies of a case another test holds, checks of removed code, of the framework or of a fake, and expected values computed with the code under test), and about 20 now assert literals or what a caller sees instead (the RFC 4231 HMAC vectors, an RFC 7638 thumbprint, rendered text). A few members that only those tests called went with them. About 1,800 fewer lines.

## v0.1.0 (2026-11-15)

The first release: a single-node reverse proxy for homelabs with a web dashboard, a REST API, MCP and a CLI. The image is `ghcr.io/hizkifw/paduraksa:0.1.0` (also `0.1`), for amd64 and arm64. What it contains is the design as of Plan r31 below, plus these changes made after it:

- **Dashboard:**
  - the Security overview has live tiles that open Analytics on the right tab;
  - ACME accounts and DNS providers are tables with drawers, and a DNS provider can be renamed;
  - every reference to another object is a link;
  - API tokens can be renamed, rescoped, disabled and enabled;
  - an About page shows the build and the open-source licenses (`THIRD-PARTY-NOTICES.md`).
- **Names:** Auth providers (`/auth-providers`), Rule sets (`/rule-sets`), the Hosts list's Target column, and "Applied:" toasts for config changes.
- **Text:** the dashboard, the API reference, the CLI and the docs were rewritten in a plainer voice with one fixed vocabulary (`docs/design/dashboard.md`, "Voice and vocabulary"). The API reference renders the doc comments' references as field names.
- **Docs:** the design pages are a Contributors section, and the threat model has an operator page and a full analysis.

## Plan r31
The v0.1 candidate. M11 is done: request timing, server settings in the dashboard, security history, the Analytics tabs, `paduraksa doctor` and the docs site on www.paduraksa.org, then a final pass of bench, fuzz, soak and review.

- **Request timing ([observability.md](docs/design/observability.md)):** each request is timed by stage. The stages are the TLS handshake (on a connection's first request), body read, gate, upstream connect, upstream wait and response send. Each stage records where it starts, still within the 192-byte access-log slot at 0 B per request. The live tail draws them as DevTools' Timing tab: chronological, on one axis, with a tooltip per stage. Derived rows (forwarding the request, preparing the response, unaccounted) make the rows add up to the total. The bench shows no measurable cost.
- **Server settings ([config.md](docs/design/config.md)):** retention (90 days by default), the sign-in policy, notifications, access-log query strings, the Cloudflare refresh, the DNS-01 check, MCP and the public connection limits move from the environment into the config (`settings.server`).
  - Each setting is declared once in `ServerSettingCatalog`.
  - The precedence is an explicitly set environment value (shown read-only), then the stored value, then the default.
  - Most apply live. Changing them needs the `server:write` permission.
  - Settings, Server has a card per group. Each setting has an address (`/settings/server#mcp-enabled`) that scrolls to it, focuses it and highlights it, and the hints that used to name environment variables now link to it.
- **Security history ([observability.md](docs/design/observability.md)):** the gate's refusals by kind and its security counters are rolled up per minute. The security overview is read over a range, so a restart no longer resets it.
- **Statistics layout ([dashboard.md](docs/design/dashboard.md)):**
  - Analytics is three tabs (Traffic, Visitors, Security) under one range picker kept in the address.
  - The overview leads with a live one-hour strip.
  - Chart hover is a real tooltip in local time.
  - Every time, date, duration and number a person reads goes through `DisplayFormat`, ready for user preferences.
  - The skeletons are the loaded components' own frames, so nothing shifts when the data arrives.
- **Proxy:**
  - Upstream connect and idle timeouts. The idle one defaults to an hour, so a quiet WebSocket is no longer cut at 100 s.
  - Strip-prefix and add-prefix on routes.
  - Custom request and response headers per host and route.
  - Brotli and gzip compression, off by default.
  - A workaround for Kestrel losing an HTTP/2 response on a reused stream ([dotnet/aspnetcore#69690](https://github.com/dotnet/aspnetcore/issues/69690)). It turns itself off once the runtime has the fix.
  - A passive health policy that keeps the upstream's reactivation period.
- **Graceful stop ([hosting.md](docs/design/hosting.md)):**
  - WebSockets get 1001 Going Away when the drain starts.
  - Kestrel's minimum data rates stay enforced while draining.
  - The core's flush has its own budget.
- **PROXY protocol:** the parser is two NuGet packages (`Paduraksa.ProxyProtocol` and `Paduraksa.ProxyProtocol.AspNetCore`), released on their own `proxyprotocol-v*` tag.
- **API ([admin-surfaces.md](docs/design/admin-surfaces.md)):**
  - Kebab-case paths everywhere.
  - One pagination shape and one status per verb.
  - `GET /api/v1/version`.
  - Every query parameter and response is described in the shipped OpenAPI file.
  - The simulator takes a draft target (`{kind: "draft"}`) and simulates the caller's draft as its review would apply it.
- **MCP:**
  - Agents put changes in the user's draft unless asked to apply, and simulate the draft before reporting.
  - The sandbox child closes every inherited descriptor first.
  - It can signal only itself.
  - Its regular expressions time out after 1 s (Jint 4.18).
  - `Atomics.wait` is refused.
  - An expired draft is changed by nothing (410 `draft.expired`).
- **CLI ([cli.md](docs/automation/cli.md)):** `paduraksa doctor` checks the host. It covers the data directory and file modes, free space, the master key's source and whether it opens the vault, both databases' migrations, and the configuration's validity. It makes no outward request unless run with `--check-clock`.
- **Docs:**
  - The install guide is a task-oriented user guide with screenshots.
  - The site is MkDocs Material on www.paduraksa.org, with a landing page.
  - The README has a new screenshot and an Open Graph card.
- **Final pass:**
  - The bench was recorded on a quiet machine, in `bench/results/2026-11-15-0406-baseline`. Against bare YARP, Paduraksa is at 0.98 on HTTP/1.1, 0.94 on HTTP/2 and 0.93-1.01 elsewhere, as before request timing.
  - The closed-upstream 502 page is 190.6 µs of CPU per request: the upstream connect is timed from the plaintext filter alone, since a connect callback cost about 10 µs per failed connect.
  - The fuzz ran two parallel hours on each of the sixteen targets, about 1.6 billion inputs, with no crash. New coverage was merged into the corpora.
  - The 2-hour soak at 4 134 requests a second, about 29.8 million requests per run, had no unexpected error. With one process alive for 101 minutes, memory levels off after a 30-minute climb: RSS +42 MiB/h, GC heap retained +8.5 MiB/h, descriptors and threads flat. Its harness faults are fixed: the upstream pinging the silent WebSockets, the analytics check that compared a sliding hour, and a dashboard check during the restart counted as stale.
  - A final review of everything since r30 found no security or hot-path issue. Its fixes are in, including two real bugs:
    - an MCP sandbox pool built just as MCP was switched off outlived the switch;
    - a WebSocket offered on a multi-value `Upgrade` header was aborted at shutdown instead of closed with 1001.
  - The three statistics tabs share one polling base.
- **Dependencies:** the .NET 10.0.15 servicing packages, Jint 4.18, MudBlazor 9.13 and System.CommandLine 2.0.15. Dependabot ignores the .NET 11 majors.

## Plan r30
Drafts finish M10; the threat model's gaps closed; counted body bytes; the dashboard made consistent; the design document split into an overview and per-area pages.

- **Drafts ([dashboard.md](docs/design/dashboard.md), [admin-surfaces.md](docs/design/admin-surfaces.md)):** one open draft per user, kept across restarts for 30 days; every page and picker reads the config with the draft applied; Review and Apply commit the whole set as one revision with one audit event. Apply is whole or nothing: the review returns a token covering what would be committed, and an apply whose plan no longer matches it, or with any entry changed elsewhere, commits nothing and shows the fresh review (the owner's rule). `/api/v1/drafts` behind `config:write`; MCP applies need the review's token.
- **Threat model ([threat-model.md](docs/threat-model.md)):** assets, boundaries, attackers by boundary with the mitigations and their tests; its small gaps closed: the MCP child's network and its routes back to the parent shut by Landlock and a seccomp filter (G2), the master-key warning and the key-file secret in compose (G3), the admin port on loopback in compose (G4), the Operator role described honestly (G5), `paduraksa.db` at 0600 (G7), CodeQL and an explicit NuGet audit (G9), the README (G13).
- **Connections ([hot-path.md](docs/design/hot-path.md)):** a per-IP connection cap (256 by default) and a connection deny list from a named access list, both before TLS on TCP and QUIC, trusted proxies exempt (G1); the public listeners' slow-client and connection limits set explicitly (G8).
- **Upstreams and certificates ([vault-and-certificates.md](docs/design/vault-and-certificates.md)):** Host header modes (the client's, the destination's, a fixed name) with SNI following the Host sent, at 0 B per request; `_acme-challenge` CNAME delegation; DNS-01 tested against a validating Pebble; local CA root rotation, with new roots unlimited and name constraints only when the operator chooses names (the owner's decision).
- **Counted body bytes ([observability.md](docs/design/observability.md)):** the bytes actually sent and received per request, including the proxy's own answers and WebSocket frames, replace the declared `Content-Length` in metrics, analytics, Prometheus, the access log and the live tail; bytes in are new everywhere; 0 B per request, 0.4-2 % of throughput in the bench.
- **Notifications ([observability.md](docs/design/observability.md)):** a durable database outbox with at-least-once delivery (an event ID on every webhook), retries, and a notification history page and API.
- **Dashboard:** one SegmentedControl, CopyableCode and pill style across every page, floating labels, ChoiceCards, one primary action per list page; the MCP setup prefilled in the new-token drawer; no second-factor nagging on the overview (the setup checklist and Users show it); Analytics without its accuracy note, the visitors' error under the count.
- **API description ([admin-surfaces.md](docs/design/admin-surfaces.md)):** shipped as a generated file instead of generated on the first request of every boot (9 s of CPU), with a test that fails when it drifts.
- **Logs:** a client that went away mid-write is one Debug line and a counter, not an Error with two stacks.
- **Tests and CI ([testing.md](docs/design/testing.md)):** the load-sensitive flakes fixed at their cause and written up in development.md; CI runs two test apps at a time; the fuzz corpora grown by an hour per target (no crash).
- **Docs:** `docs/PLAN.md` is now an overview; the as-built detail moved to `docs/design/`, the changelog to this file.

## Plan r29
M10 interop (all but drafts) and traffic analytics.

- **Backup and restore (§8.4):** an Owner-only, passphrase-encrypted (Argon2id, chunked AES-256-GCM) online archive of the config and the vault, its keys re-wrapped under a backup-only key so it restores on a fresh machine under that machine's master key; `paduraksa backup|restore`, `POST /api/v1/backup`, Settings > Backup; one server per data directory (`run/server.lock`).
- **YAML import and export (§11.4, §11.5):** a friendly format with names and optional IDs that round-trips to the identical revision, merge and replace through the pipeline with dry-run, the API, the CLI (a client of the running instance) and Settings > Export and import; a `yaml-import` fuzz target.
- **MCP in code mode (§11.2):** two tools, `search` and `execute`, running stock Jint in a child process that the parent limits from outside and kills on any breach (time, CPU, memory, requests, protocol, frames bound to their run); the request policy (refused list, confirm or dry-run, the token's identity) stays in the parent; off by default (`Paduraksa:Mcp:Enabled`).
- **Analytics (§7.4, §12):** visitors and content, clients and bots, computed in the access-log drain off the request path (HyperLogLog visitors with a per-process salt, Space-Saving top-N, an own user-agent classifier that skips work when the drain falls behind, robots.txt parity for bots ignoring it), 5-minute, hourly and daily rollups, and an Analytics page.
- **Tests (§15):** the CI-only flakes found on the 4-core runner fixed at their cause (fake clocks moved before a wait was armed, parallel test classes sharing process state, bUnit's 1 s default).

## Plan r28
after M9: fuzz targets for M8/M9, quieter logs, an honest metrics timeline.

- **Fuzzing (§15):** `error-page`, `upstream-error-replacement` and `access-log-tail` targets, config generators that reach the M8 settings, and two long rounds of all nine targets (no crash; one allocation in the access-log formatter found and fixed).
- **Logs (§7.4):** a client that vanished mid-write is one Debug line and a counter (`paduraksa_connection_errors_total{kind="peer_gone"}`), not two Error stacks per connection.
- **Metrics (§7.4):** every observed minute is stored with its observed seconds, so downtime is a gap and never stitched; observed time is monotonic and a stall that served requests counts as observed; graceful stop writes the partial minute and a minute written twice merges; the 1 h view is seeded from the rollups at boot; the charts break their lines at gaps.
- **Dashboard (§12):** the hosts list keeps the maintenance and enable controls inside the row.

## Plan r27
M9 done: the live tail.

- **Tail (§7.4):** the access-log drain, still the ring's one reader, offers each entry to a bounded in-memory hub after the file line; viewers get bounded drop-oldest channels with filters, and conversion and redaction happen outside the hub's lock. The tail shows only what the file would: one shared escaper, the file's query cap and redaction, and a host with logging off is in neither. The request path is unchanged at 0 B.
- **Surfaces (§12, §11.1):** a Live tail page under Insight (filters, pause, batched rendering, an entry drawer that opens the simulator), and `GET /api/v1/logs/tail` as Server-Sent Events behind `logs:read`.

## Plan r26
M9 part 2a: upstream health state and notifications.

- **Health (§7.4):** a watcher reads YARP's verdict per destination once a second, off the request path; a change must hold 10 s, a flapping destination is reported once, and a publish reports nothing. Each change is audited and shown as status dots on Upstreams, the hosts list and the overview.
- **Notifications (§5.1):** ntfy, Gotify, Discord, a signed webhook and email (MailKit) channels, their secrets in the vault behind a lend-only capability; events for upstream down/up, certificate expiry at 30/14/7/1 days, ACME failure and recovery, and sign-in lockouts and new addresses; a bounded dispatcher with retries and storm digests; Settings > Notifications.

## Plan r25
Property tests and coverage-guided fuzzing.

- **Property tests (§15):** CsCheck 5.0.0 with a fixed base seed, per-test case counts and `PADURAKSA_PROPERTY_SCALE` / `PADURAKSA_PROPERTY_SEED` for deeper runs. Differential checks of the canonical path (also against real Kestrel), the glob automaton, rule-set and access-list verdicts, the simulator against the real gate, the forward-auth cache key and owned headers, the access-log formatter, and the config pipeline (a document that validates compiles; canonical JSON is idempotent and round-trips).
- **Fuzzing (§15):** `fuzz/` with SharpFuzz and libFuzzer harnesses for PROXY protocol, the proof-of-work cookie and form, `Authorization: Basic`, the client-address headers and a forward-auth provider's answer; a committed corpus for each, replayed on every commit by `Paduraksa.Tests.Fuzz`; `scripts/fuzz.sh` and a manual and nightly workflow that uploads crashes.
- **Fixes the new tests found:** the simulator's decoding of `%5C` (a backslash, as Kestrel decodes it); the forward-auth cache key now includes the scheme and the standard hint headers (`User-Agent`, `Accept`, `Accept-Language`, `X-Requested-With`); the access log escapes NEL, the other C1 controls and U+2028 / U+2029; the validator refuses a custom `Server` header that the global defaults leave without a value, as the compiler does.

## Plan r24
M9 part 1: metrics.

- **Counters (§7.4):** per host, route, upstream and destination in striped per-core tables with log-linear latency histograms, recorded from the access-log completion at 0 B; slots carry a version, so a request that outlives its slot's grace never counts for the next owner.
- **Exposure (§7.4):** `System.Diagnostics.Metrics` and a Prometheus `/metrics` on the admin port behind `metrics:read`.
- **History (§7.4):** a one-second sampler into an hour of ten-second buckets, one-minute SQLite rollups keyed by typed ID with retention, summed in SQL.
- **Dashboard (§12):** the home page shows live traffic: rates, errors, latency percentiles, two charts, the busiest hosts and the upstreams' errors. Bench: h1 -1.1 %, h2 -2.6 % throughput.

## Plan r23
M8 done: custom error pages and maintenance mode.

- **Error pages (§7.3):** a page per status at every settings layer, either a message in the built-in layout or the operator's own document, with variables written from precompiled byte segments at 0 B; a dashboard preview that is the proxy's own rendering, byte for byte.
- **Maintenance mode (§7.3):** per host, with a status, `Retry-After` and a bypass named by an access list; never on an admin host.
- **Upstream errors (§7.3):** opt-in replacement (`html` or `any`) decided when the response starts; the upstream body is closed unread; never for upgrades, event streams, gRPC or the admin host.

## Plan r22
M7 done: access lists, auth and WAF.

- **Access lists and passwords (§7.3, §8.2):** named access lists (`acl_`) replace the inline IP allow list, with IP and country allow/deny and HTTP basic auth, `satisfy` all or any, and a conversion of the old documents on read. Each user's password is a vault credential (a PBKDF2 verifier, and a verification cache whose entries live until five minutes after their last use), the document names its credential and nothing else, and a password check that finds no slot waits in a bounded line (32 places per slot, 16 per client, a 10-second wait) instead of being refused. A decision that needs the line is `PolicyAction.Defer`, which the gate awaits and resumes the chain after.
- **Geo (§7.3):** `CF-IPCountry` from a trusted Cloudflare peer only, as country rules of an access list (Tor and unknown included); a local database is left for later.
- **Browser check and rate limits (§7.2, §7.3):** the proof-of-work gate (HMAC-signed, address-bound, expiring cookies, a pure-JS solver in workers, the key in the vault) and rate-limit policies (one fixed table, 16-bit policy slots, a sweeper, `Retry-After`), with S6 continuity under publishes.
- **Request limits and rule sets (§7.3):** body, header and request-target limits per host with a body override per route, answered before the upstream sees any; rule sets (`rs_`): ordered path, method and user-agent rules (exact, prefix, a bit-parallel glob, a NonBacktracking regex) that deny, drop or allow, with three presets that are copied to edit.
- **Cloudflare (§7.6):** the edge ranges refreshed daily and stored without a revision, origin lockdown, Authenticated Origin Pulls with a replaceable CA, and the anti-spoofing header stripping.
- **Forward-auth (§10.2, §7.3):** auth providers (`authp_`) with authentik, Authelia and oauth2-proxy presets, referenced from host, profile, defaults and route settings; a `GET` carrying only the standard credential headers and the original request in `X-Forwarded-*`, the provider's identity headers copied upstream and the client's own removed first, a 401, 403 or redirect relayed (a sign-in redirect for oauth2-proxy), every failure closed (502, 503, 504); a per-provider, per-configuration decision cache of the allows of requests that carry credentials, keyed on them and on the provider's own headers, 0 B on a hit, and a call that allocates and is bounded to 64 at a time; a simulator step that makes no call; no vault key.
- **Robots and error pages (§7.3):** the managed robots.txt (passthrough, disallow all, block AI crawlers, custom), and the built-in HTML pages for every gate and upstream error, from one template, for a browser only. Custom pages stay in M8.
- **Security overview (§12):** `GET /api/v1/security/overview` and a page with the gate's counters and live rates and each host's protections (access list, rate limit, browser check, robots.txt, rules, sign-in, Cloudflare), with the routes that differ.
- **Simulator (§7.7):** a trace step for each new policy (access list, rate limit, browser check, robots.txt, request limits, rule set, forward-auth), with parity tests, under the rule that a simulation changes no state.
- **Config write path (§6):** after an external review, one writer in one process, `ConfigService` split by responsibility, one permission check for every surface, no optional constructor parameters in Application, and the unused projection tables dropped.
- **Dashboard (§12):** pickers for rate limits, access lists, rule sets and auth providers by name, each with a "New ..." that is staged into the host and applied in one revision; pages for each; every one checked in a real browser at 1280 and 390 px.
- **Tests (§15):** `scripts/test-ci-like.sh` runs the suite on the official SDK with four cores; the timing, key-file and upload tests were made to wait on signals; 0 B assertions cover the synchronous verdicts of the new policies.

## Plan r21
The review of r20 folded in, before M7.

- **Settings (§5.3):** one merge for every consumer (`HostSettingsLayers`: `Merge`, `Resolve`, and `BuiltIn` from typed constants stated once); the shared enums in Core, with their wire spelling registered in both JSON contexts; canonical JSON drops a nested record that sets nothing (`ISettingsLayer.SetsNothing`); the per-host response headers are one compiled list (`ResponseHeaders`), applied by the gate, by the reapply after a forward and by one YARP transform.
- **Tests (§15):** the settings and response headers are table-driven (`SettingsInheritanceTests`, `ResponseHeaderMatrixTests`, `HostSettingsFieldsTests`, `CanonicalConfigGoldenTests`, `SharedEnumWireTests`), and a reflection test walks the merge from the contract; the integration suites share one host per class (`SharedFixtures`) and wait on signals instead of delays, which halves their time; a log flush wakes the writer instead of waiting for its tick.
- **Dashboard (§12):** the settings fields bind to the contract record through reusable inherit rows (`SettingRow`, `InheritSelect<T>`, `HstsMaxAgeField`, `AllowListField`), and the flat form model is gone; the three draft drawers share `DraftDrawer<TModel, TConfig>`.
- **Cleanups:** `SnapshotCompiler` split into partials by concern; the gate's response-header buffer bounded, with the bound enforced at compile time; the simulator counts request limits in UTF-8 wire bytes; the never-throw log rule lives in one `BestEffort` helper; `AdminCaller` is bound as a handler parameter, behind a convention test that every caller requirement has its filter; a publish that faults or is cancelled is logged.
- **Comments:** restating summaries, narration, history notes and nearly all `PLAN §` references taken out of the code; what stays is invariants and reasons.

## Plan r20
M6 done.

- **Host settings (§5.3):** HSTS (`max-age`, `includeSubDomains`, `preload`; preload judged on each host's resolved settings), the access-log switch, where the request ID is sent (upstream and client, either, or off) and the `Server` header (`Paduraksa` without a version, a custom value, the upstream's own, or removed), each through global defaults → profile → host, precomputed per host and applied at 0 B. Kestrel's own `Server` header stays off.
- **Gate (§7.2):** `X-Request-Id` adopted from a trusted proxy or generated; HSTS only on trusted HTTPS and never for an IP-literal or loopback name, never on a 421; the per-host response headers re-applied after a forward YARP cleared. The simulator gains HSTS and `Server` header steps (§7.7).
- **Logs (§7.4):** the access log, one escaped, redacted line per request through a lock-free ring and a background drain, and the error log (Warning and up by default), both in `<data dir>/logs` with rotation by size and day, background gzip and retention by count, age and total size; the Logs page and `GET /api/v1/logs` behind the new `logs:read` permission (§12, §11.1).
- **Dashboard (§12):** filler copy cut (no overlines, leads only for what a page can't show), sticky sessions and active/passive health checks named as admins know them, and layout fixes in the upstream drawer and the logs page; the instance-name badge and its option are gone.

## Plan r19
M5 done.

- **Container (§16):** the Noble image (libmsquic, non-root with `NET_BIND_SERVICE`, `doctor --liveness` healthcheck), `deploy/compose.yaml`, a systemd unit and `docs/install.md`; list options accept a comma-separated value; an opt-in container smoke test.
- **Data Protection (§8.2):** the admin's key ring sealed in the vault; the public app's ring is ephemeral.
- **Dashboard (§12):** Blazor Server with MudBlazor: sign-in with TOTP and revocation reaching open circuits, hosts, upstreams, review-before-apply with Undo, history with diff and rollback, the simulator, certificates with live ACME progress, ACME accounts, DNS providers, settings (defaults, profiles, users, API tokens), My account and the audit page; the first-run wizard (§12.1) with a local QR encoder.
- **Hygiene:** confusable and invisible characters removed and forbidden by a test; CI made deterministic on a shared runner (an atomic `master.key` creation among the fixes).

## Plan r18
Milestones reordered after M5 for a usable homelab deployment: **M6 HSTS + logs** (HSTS settings; plaintext access and error logs on disk with rotation and gzip compression), **M7 access lists, auth & WAF** (old M6, plus basic auth, forward-auth and the PoW gate moved forward from Later), **M8 custom error pages** (with robots and maintenance mode, split out of old M6), **M9 observability** (old M7), **M10 interop** (old M8), **M11 release v0.1** (old M9). References in this plan are renumbered (the changelog keeps the numbers of its time). Code comments still carry the old tags (`TODO(M6)` meaning the WAF, `M7` metrics, `M8` interop, `M9` release) until they are next touched: old M6 → M7, M7 → M9, M8 → M10, M9 → M11.

## Plan r17
M4 done.

- **Simulator (§7.7):** the gate reports to a struct tracer (no-op in production); `SimulateAsync` runs the real gate over live, stored or draft config, with Kestrel-faithful request building and real-socket parity tests.
- **Admin (§10.1, §11.1):** cookie and bearer authentication, CSRF, the first-run setup gate, throttling, hardening headers, the source allowlist and the loopback plain-HTTP listener; identity and resource endpoints with RFC 9457 problems (one dotted lowerCamelCase code convention), If-Match/ETag, dry runs, cursor pagination, OpenAPI 3.1 and offline Scalar docs; `POST /api/v1/simulate`.
- **Admin certificate (§3):** issued by the local CA, hot-swapped, recovered from the vault, never served to proxied hosts, with a lock-out-safe fallback and an anonymous root download.
- **Admin through the proxy (§3.1):** the internal admin listener (Unix socket or TCP fallback), the `__admin` cluster with a per-process hop secret, and a lock-out guard that simulates the caller's own request.
- **Stability:** awaited certificate recovery before the listeners, the scheduler gated on listener readiness, a narrowed ARI `replaces` retry, and the Integration suite made deterministic. The setup token is printed in a banner (the owner's one exception to "no secrets in logs").

## Plan r16
M4 identity core built: users, roles and permission sets, sessions, API tokens, TOTP in the vault with replay protection, recovery codes, lockout, first-run setup token, the admin CLI commands and the permission-based authorizers (§5.2, §8.2, §10.1, §12.1). Session cookies carry no Data Protection layer (§4.3). The HTTP admin app is the next wave.

## Plan r15
M3 done.

- **Vault (§8.2, §8.3):** envelope encryption (a DEK per value under the KEK, AES-256-GCM, AAD binding purpose, ID and version), KEK sources with a check value, `paduraksa vault rotate-kek`, and a KEK check in every sealing transaction. Secrets, MAC keys, the authenticating HTTP handler (refusals are `SecretTransportRefusedException`) and the JWS signer. Certificates: staged keys for CSRs, chain attach with key, name, validity and signature checks, PEM/PFX import with KDF limits, self-signed and local-CA leaves capped at 825 days, one cached `SslStreamCertificateContext` per certificate, and a public-data catalog.
- **Certificates (§9.2):** the inventory selects per name; the upload, self-signed, local-CA and delete flows order vault and metadata so nothing hidden is served; recovery re-registers what the vault holds after a database loss, and finishes an audited delete instead of resurrecting it. The placeholder is off in Release builds.
- **ACME (§9.3):** the RFC 8555 client with ARI; accounts, orders and DNS providers tables; issuance that resumes from the CA's order status and repairs an attach whose registration was lost; HTTP-01 from the gate; the renewal scheduler (ARI window, ⅓-lifetime fallback, kind-based backoff with `Retry-After` floors) runs in the core host and drains before the public app stops. Extra trusted roots for private CAs.
- **DNS-01 (§9.4):** Cloudflare and deSEC over the vault handler, batched deSEC writes, and a propagation check against the zone's authoritative servers with its own small DNS client.

## Plan r14
M3 foundations. Shared EF/SQLite infrastructure moved into `Paduraksa.Storage`, which Data and Vault reference (§1, §5; the §14 M3 open item is closed). The vault capability contracts are written in `Paduraksa.Core.Vault` (§8.2): the authenticating HTTP handler is the whole transport and never exposes the credential, secrets carry their allowed hosts and MAC algorithm, certificates are replaced atomically under a stable ID with staged keys, and enums persist by name. Certificate, ACME account and DNS provider storage and compile-time decisions are recorded (§9.1), and account key rollover is deferred (§9).

## Plan r13
Request simulator designed (§7.7): runs the real gate over live, stored or draft config through a zero-cost generic tracer, with parity tests. Its core moves forward to M4; M6 adds a trace step per policy (§12, §14).

## Plan r12
M2 done. The config document is the source of truth and the EF entities are its projection (§6.4). Typed IDs reach the proxy model. Canonical JSON, validation and diff work over the document. The compiler resolves the settings layers and places IP allow lists in the host and route chains (§6.4). Commands carry per-object versions that are revision numbers, and rollback is committed as a new revision. The audit log is a hash chain. Startup recompiles the latest revision, and `last-good.json` gives a degraded start or a restore (§6.1, §6.4, §11.3). The M3 open items now include the placeholder certificate (§14).

## Plan r11
M1 done. S7 baseline recorded in `bench/results/2026-11-07-baseline.md` (§13, §14). §1 lists `Tests.Proxy` and `Bench.Runner`. §7.5 describes the as-built builder; the slim-builder note is kept as spike history.

## Plan r10
M1 proxy core as built: snapshot model and store, gate, compiler input records, publisher state machine, route-matching semantics, public app on the generic host (§3, §6.2).

- Integration: public listener layout and `Paduraksa:Listen` options (`PublicHttpsPort`, `Http3`, PROXY protocol per listener) (§3). Typed `Certificates`/`TrustedProxies` snapshot slots, certificate references through `IServerCertificateResolver`, and certificate hot swap by publishing (§6.2, §7.2 B). Client-IP resolution through the global trusted-proxy policy, ClientInfo on QUIC verified (§7.2 A/C, §7.5, §7.6). Exact upstream forwarding-header semantics, every `cf-*` header stripped unless trusted, one trusted request scheme for the redirect and `X-Forwarded-Proto` (§7.2 C/E, §7.6). Per-host TLS settings re-checked per request, 421 on a weaker coalesced connection (§7.2 B/C). S6 scoped to YARP health in M1; rate-limit and metric continuity moved to M6/M7 (§6.3, §13, §14).

## Plan r9
S4 outcome: typed IDs through EF Core conventions, JSON IDs as strings and never joined against column IDs in SQL, pragmas and timeouts, Int64Ordered seeding (§4, §5). S3 outcome (0 B gate, realistic Kestrel/YARP costs, generic-host pipeline instead of `WebApplication` for the public app, per-connection/per-request state mechanisms, host lookup, IP parser, allocation-test rules) (§7.1). M0 complete.

## Plan r8
Native Cloudflare client-IP handling: `Proxy`/`Tunnel` modes, auto-refreshed edge ranges, anti-spoofing header stripping, `CF-IPCountry` geo, origin lockdown, Authenticated Origin Pulls (§7.6, M1/M6).

## Plan r7
Hosting hardened after review (§3). A stop or signal during startup aborts the start and exits 0. The exit codes are listed in full, including failed stops and disposal. Startup errors print without a stack trace. `IOptionsFactory` also resolves to the validated options. A relative data directory resolves against the content root.

## Plan r6
License decided: Apache-2.0 (§17).

## Plan r5
S2 outcome. The gate selects the YARP endpoint, routes are path-only, and `ConfigureEndpoints` metadata and the route-ID generation scheme are dropped. Publish waits for YARP's `ConfigurationApplied`. Destination-ID stability rules and the required custom-pipeline steps are recorded (§6.1, §6.2, §6.3, §7.2).

## Plan r4
M0 outcomes folded in.

- The process runs three hosts (public, admin, core) with defined startup, shutdown and exit codes (§3).
- Custom UUIDv7 generator, with `Guid.CreateVersion7` banned. Int64Ordered is documented as predictable and gets `Observe` seeding. The STJ source-gen converter factory requirement is recorded (§4).
- S1 result: per-SNI and hot-swap work on QUIC, so the H3 fallback is dropped. Listener layout, ALPN and chain pitfalls, the QUIC-side IP gate and the libmsquic image notes are added (§7.2, §7.5, §16).

## Plan r3
Final review comments.

- Spikes renumbered S1-S7. S6 (state continuity) now also verifies YARP health continuity and runs in M1 with S7 (baseline).
- Rate-limit keys carry a 16-bit policy slot so the sweeper can find each entry's policy (§6.3, §7.3).
- Confirmed both `MapReverseProxy` overloads return `ReverseProxyConventionBuilder` in YARP 2.3.0 (§6.2).
- Healthcheck wording reconciled (§11.3, §16).
- `__Host-` cookies need `Path=/` (§3.1).

## Plan r2
Incorporated the first review.

- State continuity across publishes (§6.3, S6).
- HTTP/3 fallback and `Alt-Svc` public-port handling (§7.5, S1, §16).
- YARP metadata hook confirmed + route-ID fallback (§6.2, S2).
- Verified the `Guid` big-endian APIs (§4.2, S4).
- Passkey library budget (§10.1).
- OCSP stapling cut (§9).
- PROXY protocol moved to the connection stage, v1+v2 (§7.2).
- Upstream DNS refresh + mTLS client certs (§5.1, §8.2).
- Expiry warnings for all certs (§5.1, §9).
- Admin-through-proxy design + trusted-header hard rule (§3.1, §10.1).
- Static hosts cut from v1 (§5.1).
- Hostname normalization, error-page replacement without buffering, startup recompile, rate-limit bit layout, SQLite floor, ArchUnitNET, `/healthz` and `/readyz`.
