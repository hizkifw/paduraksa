# Developing Paduraksa

For contributors: how to build, test and publish, and how to write tests that don't flake.

## In short

- Build with the .NET 10 SDK. Warnings are errors, and CI runs `dotnet build`, `dotnet test` and `dotnet format --verify-no-changes`.
- Write ASCII in every tracked file. `NoConfusableCharactersTests` fails on a smart quote, an en dash or a homoglyph.
- Tests that need Chromium, libmsquic or Docker skip locally. CI sets `PADURAKSA_REQUIRE` so that a missing one fails instead.
- Property tests run in `dotnet test`, and fuzz corpora replay on every commit. Deep runs are manual or nightly.
- `scripts/test-ci-like.sh` (official SDK, Release, 4 cores) reproduces what CI sees. Fix a flake at its cause, and see [Writing tests that don't flake](#writing-tests-that-dont-flake).
- The API description is a committed copy, `openapi.v1.json`. Regenerate it when the API changes.
- A new database table, migration or third-party package has a step each, listed below.
- The docs site builds with `mkdocs build --strict`, and publishes only from a manual run.

You need the .NET 10 SDK. Docker, a Chromium and libmsquic are optional locally: the tests that need them skip without them (see [Tests that need something installed](#tests-that-need-something-installed)).

## Build and test

```sh
dotnet build
dotnet test
dotnet format --verify-no-changes
dotnet run --project src/Paduraksa.Server --launch-profile dev
```

Warnings are errors, and CI runs all three checks.

Write ASCII. `NoConfusableCharactersTests` (architecture tests) fails on an ambiguous or invisible Unicode character
anywhere in a tracked file (an en dash, a smart quote, a non-breaking or zero-width space, a Greek or Cyrillic homoglyph),
because editors flag them and every reviewer has to look twice. The test's remarks list what stays allowed (box drawing,
arrows, `§`). `./scripts/check-confusables.sh` is the same check as one grep.

## Tests that need something installed

Three kinds of test need more than the SDK, and skip when it is missing:

| Needs | Tests | Locally |
|---|---|---|
| Chromium | the Playwright browser tests of the dashboard (`Paduraksa.Tests.Dashboard/EndToEnd`) | `PADURAKSA_E2E_CHROMIUM=/usr/bin/chromium`, or `playwright.ps1 install chromium` (see `PlaywrightBrowser`) |
| libmsquic | the QUIC and HTTP/3 tests (trait `Transport=Quic`) | install it, or `tests/Paduraksa.Tests.Proxy/Tls/run-quic-tests.sh` runs them in Docker |
| Docker and the Pebble image | the ACME tests against Pebble (`Paduraksa.Tests.Issuance`, `Paduraksa.Tests.Integration/Acme`); the container smoke test is separate and needs `PADURAKSA_CONTAINER_TESTS=1` | `docker pull` works; `PADURAKSA_PEBBLE=off` skips them on purpose |
| Docker and the PostgreSQL image | the typed-ID round trip on PostgreSQL (`Paduraksa.TypedIds.Tests`, `PostgresRoundTripTests`) | `docker pull` works; `PADURAKSA_POSTGRES=off` skips them on purpose |

The test containers (Pebble, challtestsrv, PostgreSQL) run on Docker's host network, because a new bridge interface makes Chromium drop in-flight requests in the browser tests. They listen on probed loopback ports. Only Linux's host network reaches the host's loopback, so on macOS and Windows the Pebble and PostgreSQL tests skip.

**`PADURAKSA_REQUIRE`** turns a skip into a failure for what it names, a comma-separated list of `playwright`, `quic`, `pebble` and `postgres` (`tests/Shared/Requirements.cs`). CI installs all four and sets all four, so a runner that loses one goes red ([testing.md](design/testing.md#what-ci-runs-and-sleeping-in-tests) says why). Nothing changes locally unless you set it, for example `PADURAKSA_REQUIRE=quic` to check that a QUIC run is not all skips (`run-quic-tests.sh` sets it).

## Property tests and fuzzing

Two kinds of test go beyond examples ([testing.md, Property tests](design/testing.md#property-tests)).

**Property tests** (CsCheck) sit in `Paduraksa.Tests.Proxy` and `Paduraksa.Tests.Unit` next to what they test (`*PropertyTests`) and run in `dotnet test`. A property
checks the code against a slow, obvious model on generated input. Every case's seed is derived from a fixed base, so a run is the same every time, and a failure
prints the shrunk input and the seed that reproduces it. Case counts are set per test; `PADURAKSA_PROPERTY_SCALE` multiplies them and `PADURAKSA_PROPERTY_SEED`
moves the base, so a deep run is one line:

```sh
PADURAKSA_PROPERTY_SCALE=50 PADURAKSA_PROPERTY_SEED=7 dotnet test --project tests/Paduraksa.Tests.Proxy --filter-class "*PropertyTests"
```

A counterexample becomes a plain test beside the code it found a bug in, and the fix is its own commit.

**Fuzzing** (SharpFuzz and libFuzzer) covers the parsers that read raw attacker input: the harnesses are in `fuzz/`, the committed inputs of each target in
`fuzz/corpus/<target>/` and the inputs that once crashed one in `fuzz/regressions/<target>/`. Every commit replays all of them through the targets without libFuzzer
(`Paduraksa.Tests.Fuzz`, or `scripts/fuzz.sh --replay`). A real fuzzing run is manual or nightly (`.github/workflows/fuzz.yml`):

```sh
scripts/fuzz.sh --list                                   # the targets
scripts/fuzz.sh --time 600                               # every target, ten minutes each
scripts/fuzz.sh --target proxy-protocol --time 3600 --merge   # one target, an hour, then keep what it found
scripts/fuzz.sh --target typed-id --jobs 8 --nice 19 --time 1800 --merge   # one target on 8 cores, at the lowest priority
```

`--jobs N` passes libFuzzer's `-fork=N`: one target runs in N worker processes that share one corpus (without it, one process per target). `--nice N` runs libFuzzer under `nice -n N`,
so a long run leaves the machine's other work its cores. Both are off by default.

It publishes the harness to `artifacts/fuzz/bin`, instruments the proxy's assemblies (the parser's among them) there with the pinned `sharpfuzz` tool and runs the pinned release of
`libfuzzer-dotnet` (downloaded once into `~/.cache/paduraksa`). A crash is a file in `artifacts/fuzz/crashes/<target>/`. To keep it: copy it to
`fuzz/regressions/<target>/`, fix the bug and add a unit test next to the code. The targets are `scripts/fuzz.sh --list`; each states its properties in the remarks of its class (`fuzz/Paduraksa.Fuzz.Targets`), and the table is in [fuzz/README.md](../fuzz/README.md). Adding one means registering it in `FuzzTargets.All`, writing its seeds (`Paduraksa.Fuzz seed`) and running it for a while with `--merge`; the nightly job's timeout has to grow with the count (`FuzzWorkflowTests` checks it). `Paduraksa.Fuzz seed` writes a target's well-formed starting inputs (`fuzz/corpus/<target>/seed-*`).

## Releasing the application

1. Review the **Unreleased** section of the [changelog](changelog.md). Call out migrations, changes to defaults, traffic routing and anything an operator must do before rollback. Update the fallback version in `Directory.Build.props` for the release. Keep package versions independent.
2. Run the Release build, tests, formatting check and strict documentation build described on this page. Check the dependency audit and regenerate both notice files if packages changed. Confirm CI, CodeQL and Docs passed on the commit you intend to tag.
3. Rehearse an upgrade from the last stable image on a disposable copy. Take an [encrypted backup](operating/backups.md) first, then check startup migrations, `doctor`, sign-in and representative routes. Restore that backup on a clean volume with the new image and repeat with the old image to verify rollback.
4. For a candidate, push an annotated application tag such as `v1.2.3-rc.1`. The tag supplies the image's version. CI checks `paduraksa --version` against the tag and commit before publishing. Verify the exact candidate image on amd64 and arm64 and allow time for renewal, notification and health jobs to run.
5. For a stable release, move the notes under a dated version heading, leave a fresh Unreleased section and tag the tested commit with the final version, for example `v1.2.3`. Confirm the exact, minor and `latest` image tags resolve as intended. Review and publish the draft GitHub release after the image is available.

For a local version check without pushing a tag, run from a clean checkout:

```sh
sha=$(git rev-parse HEAD)
docker build --build-arg PADURAKSA_VERSION=1.2.3-rc.1 --build-arg PADURAKSA_COMMIT="$sha" -t paduraksa:check .
docker run --rm paduraksa:check --version
```

Expect `1.2.3-rc.1+` followed by the full commit. An ordinary branch build uses the version from `Directory.Build.props`.

## Publishing the NuGet packages

Four packages in two families are the solution's only packable projects:

| Family | Packages | Tag |
|---|---|---|
| ProxyProtocol | `Paduraksa.ProxyProtocol` (the PROXY protocol parser, BCL only) and `Paduraksa.ProxyProtocol.AspNetCore` (a Kestrel `UseProxyProtocol` over it) | `proxyprotocol-v*` |
| TypedIds | `Paduraksa.TypedIds` (typed IDs and their source generator, packed inside it) and `Paduraksa.TypedIds.EntityFrameworkCore` (the EF Core mapping, .NET 10 only) | `typedids-v*` |

`src/Packaging.props` holds what all four share. Each family has its own file that imports it (`src/Packaging.ProxyProtocol.props`, `src/Packaging.TypedIds.props`) and holds that family's version and tags, so the families version independently. Each package has its own README, which is the package readme.

- **Every CI run** packs all four (`pack` job in `.github/workflows/ci.yml`), with warnings as errors and package validation on, and uploads the `.nupkg` and `.snupkg` files as the `nuget-packages` artifact, one folder per family. Locally, for each project:
  `dotnet pack src/Paduraksa.TypedIds -c Release -o artifacts/nupkg`, and the same for the other three.
- **The version** is the `Version` property in the family's props file (both 0.1.0). A `proxyprotocol-v*` or `typedids-v*` tag packs the family it names at the tag's version instead (`typedids-v0.1.0` gives `0.1.0`, `typedids-v0.2.0-rc.1` gives `0.2.0-rc.1`), so the tag decides. The other family is packed at its props version and not published.
- **The generator ships inside `Paduraksa.TypedIds`**, under `analyzers/dotnet/cs`, and is not a dependency of it: one package reference brings both, and their versions can't drift. `Paduraksa.TypedIds.EntityFrameworkCore` depends on `Paduraksa.TypedIds` at its own version, so tag a TypedIds release as a whole. The generator needs Roslyn 4.14, which is the C# compiler of the .NET 9.0.300 SDK and later.
- **The packages have their own tags.** They ship when they change, not with every release of the app: a `proxyprotocol-v*` or `typedids-v*` tag builds no image, and the app's `v*` tags publish no package.
  For a package tag, once `build-test` and `pack` pass, the `publish-nuget` job pushes the tagged family's `.nupkg` files to nuget.org with one `dotnet nuget push --skip-duplicate`, which also pushes the `.snupkg` symbol package beside each. A version already there is skipped.
- **No API key is stored.** The job uses nuget.org's [trusted publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing): it asks GitHub for an OIDC token (`id-token: write`, on that job only), `NuGet/login` exchanges it for an API key that lives one hour, and nuget.org grants it only to the repository and workflow file a policy names.
  Until the repository has a variable named `NUGET_USER`, the push is skipped and the job says so.
- **To enable it,** on nuget.org open your username, Trusted Publishing, and add a policy: Repository Owner `hizkifw`, Repository `paduraksa`, Workflow File `ci.yml` (the file name only, no `.github/workflows/`), Environment empty.
  Then set the variable to your nuget.org profile name (not the email address): `gh variable set NUGET_USER --body <profile name>`. The next package tag then publishes. One policy covers both families.
  Renaming `ci.yml` or moving the job to another workflow file breaks the policy until it is edited to match.
- **After a family's first release** move the lines of each of its `PublicAPI.Unshipped.txt` files to `PublicAPI.Shipped.txt`. From then on a change to the public API shows as an added line in `Unshipped`, and a removed or changed member is a build error until the shipped file says so; set `PackageValidationBaselineVersion` in the family's props file to the last version so a breaking change fails the pack. Both families are at baseline 0.1.0. The baseline is restored like any package, so a local pack of the same version left in `~/.nuget/packages` is compared instead of the published one: delete that version's folder there after testing a pack from a local source.
- **The icon** is `src/icon.png`, 128x128 and 762 bytes, made from the dashboard's `src/Paduraksa.Dashboard/wwwroot/favicon.svg` (NuGet takes no SVG). The PNG is committed; nothing in the build makes it.
  To regenerate it after the favicon changes, render the SVG, reduce it to a 48-colour palette (it can't be told from the full render: at most 3/255 per channel on white or black) and recompress it with zopfli.
  The snippet needs `rsvg-convert`, and Pillow built with libimagequant (the PyPI wheels aren't; a distro's usually is) and the `zopfli` package:

  ```sh
  rsvg-convert -w 128 -h 128 src/Paduraksa.Dashboard/wwwroot/favicon.svg -o /tmp/icon-full.png
  python3 - <<'EOF'
  import io
  from PIL import Image
  from zopfli.png import optimize

  full = Image.open("/tmp/icon-full.png").convert("RGBA")
  palette = full.quantize(colors=48, method=Image.Quantize.LIBIMAGEQUANT, dither=Image.Dither.NONE)
  raw = io.BytesIO()
  palette.save(raw, "PNG")
  open("src/icon.png", "wb").write(optimize(raw.getvalue(), filter_strategies="0", num_iterations=200, num_iterations_large=200))
  EOF
  ```
- **Targets** are `net10.0` and `net8.0`. Only `net10.0` runs the tests; the `net8.0` build is compiled (with the API analyzer and package validation) but not executed.

## The documentation site

The site you read (`mkdocs.yml`, the pages under `docs/`) is MkDocs with the Material theme. The design is in [deployment.md](design/deployment.md#the-documentation-site). The pages for contributors (`docs/design/`, `docs/spikes/`, `PLAN.md` and this page) form the **Contributors** section, and a build hook puts a note under each title that says so. A new design page goes in `docs/design/`, in the nav and in the table of `docs/design/index.md`.

Build it locally with a virtualenv outside the repository:

```sh
python3 -m venv ~/.cache/paduraksa-docs-venv
~/.cache/paduraksa-docs-venv/bin/pip install -r docs/requirements.txt
~/.cache/paduraksa-docs-venv/bin/mkdocs serve                      # http://127.0.0.1:8000, rebuilds as you save
~/.cache/paduraksa-docs-venv/bin/mkdocs build --strict            # what CI runs
python3 scripts/docs/check-site.py site                           # the links of the built site
```

- `--strict` fails on a broken link or anchor between pages. `check-site.py` checks the rest of the built HTML. External links are not fetched.
- The first build downloads the pinned API-reference bundle into `~/.cache/paduraksa-docs` and checks its integrity hash. After that it is offline.
- The API reference is the committed `src/Paduraksa.Admin/OpenApi/openapi.v1.json`: regenerate that file when the API changes ([The API description](#the-api-description)) and the site follows.
- A page has one home. Put a fact where the task is (`docs/guide/`, `docs/operating/`, `docs/automation/`), check it against the code, and link to it from elsewhere.
- Write ASCII and check headings by their GitHub slug: other pages link to `page.md#the-slug`, and `--strict` tells you when one breaks.
- Screenshots are real dashboard captures under `docs/assets/`, small and few. Take them with the Dashboard end-to-end tests (`PADURAKSA_E2E_CHROMIUM=/usr/bin/chromium PADURAKSA_E2E_SCREENSHOTS=<dir> dotnet test --project tests/Paduraksa.Tests.Dashboard -c Release --filter-class "*DraftsEndToEndTests"`), crush them to a palette (Pillow's `quantize` with libimagequant, 96 colours) and look at them before committing: a screenshot can show the machine's host name.

### Publishing it

The `Docs` workflow (`.github/workflows/docs.yml`) builds the site on every push and pull request and uploads it as the `docs-site` artifact. **It publishes nothing by itself.** To publish to GitHub Pages:

1. In the repository's Settings, Pages, set the source to **GitHub Actions**.
2. Set the repository variable: `gh variable set DOCS_PUBLISH --body true`.
3. Run the workflow by hand: `gh workflow run docs.yml` (or Actions, Docs, Run workflow). Its `deploy` job runs only for a manual run while `DOCS_PUBLISH` is `true`, and deploys the site that run built.

To stop publishing, set the variable to anything else, or delete it.

The site is served at `https://www.paduraksa.org/`, from the root. That address is `site_url` in `mkdocs.yml` (the canonical links and the Open Graph tags use it) and `docs/CNAME`. The custom domain itself is a Pages setting, and the DNS records it needs are in [deployment.md](design/deployment.md#the-custom-domain).

## Writing tests that don't flake

CI runs on GitHub's 4-core runners with the test classes in parallel, and a test that passes alone can fail there: a blocked image publish blocks every deploy.
`scripts/test-ci-like.sh` (official SDK, Release, 4 cores) is the local check; to reproduce a load failure, pin a class to the cores and load them,
for example `taskset -c 0-3 dotnet test --no-build -c Release --project tests/<project> --filter-class "*Name"` in a loop, beside a few busy loops
(`taskset -c 0-3 bash -c 'while :; do :; done' &`; `stress-ng --cpu 8` does the same). Fix a flake at its cause: a retry or a longer timeout hides the race, and a deleted check
leaves the thing unprotected. What has caused them so far:

- **A clock moved before the code armed its wait.** A fake clock advanced before the code under test has started its timer never fires it. Advance until the effect is seen,
  bounded (`AdvanceUntilAsync` in `NotificationDispatcherTests`), or wait for an internal signal that the wait is armed (the dispatcher's `Routed` counter).
- **A signal counted from the wrong moment.** A test that takes a baseline count and then waits for it to grow is satisfied by the next unrelated tick. Count from the
  state the test cares about (`LogFilesPageTests`: scrolls are counted from the render that shows the new line). If the code under test polls on a
  fixed interval, bUnit's `VerifyInvoke(id)` fails the same way: it asserts exactly one call, and the poll makes more.
- **Parallel classes sharing process state.** Environment variables set process-wide, every child process of the test process, a static. Scope to the test's own instance
  (`McpShutdownTests` asks its own server) or use a harmless sentinel.
- **A wall-clock assertion, or a rate the test keeps.** "Under 150 us a call", "20 000 entries a second": a starved runner fails them without anything being wrong. Assert the cause
  (the number of rule comparisons, that every entry arrived, that nothing allocated) and keep the timing in the benchmark project (`bench/`). A writer that must not overflow a
  ring waits for room instead of keeping a rate.
- **Asserting an exact batching or timing outcome.** Assert the invariant instead (`LiveTailPageTests` burst: every line is there, in order, whatever the batch sizes).
- **bUnit's 1 s default wait** and a thread pool of 4: `TestAssemblySetup` raises the wait to 10 s and the pool's minimum. A wait ends as soon as its condition holds, so a passing test is no slower.
- **Zero-allocation checks.** The per-thread counter jumps once, by 2-8 KB, at a random iteration, under load. `AllocAssert.Zero` re-measures and forgives one allocating call; a check
  that sums bytes by hand (`CompletionProbe`) allows one request that allocated, like `GateAllocationTests`. A real allocation happens on every call and still fails.
- **A server that answers and closes while the client is still writing.** The client sees a reset before the 413. Send `Expect: 100-continue` (`RequestLimitsEndToEndTests`;
  `AdminApiHarness.SendAsync(..., expectContinue: true)`, whose client waits 30 s for the answer), so the body goes only after it.
- **Waiting a stretch of wall time for something to happen.** A child that must burn CPU, a timer that must fire: a loaded runner gives it a fraction of the time. Wait for the
  measured thing itself (`SandboxHostileChildTests` polls the child's CPU time), bounded.
- **A typed value applied by a timer that races the leave.** MudBlazor applies a form field's text when its 250 ms debounce timer fires or the field is left. A test that types and leaves
  meant the second, but on a loaded runner the timer can fire first. The value is then queued behind the leave, and a re-render that runs before it sets the unfocused field's text back to the
  old value, so the form stays invalid with no error shown (`DrawerStackTests` timed out waiting for a stacked drawer that never submitted). The page tests' clock (`ConfigPages.SignIn`)
  is `HeldDebounceTimeProvider`, which never fires that timer, so leaving the field is the only way a typed value is applied. A test that needs the debounce itself (a search box, 300-400 ms)
  is unaffected. `HandedBackAsync` names the stack, the form's errors and its fields when a stacked drawer doesn't hand back.
- **Playwright.** Each browser test starts its own Chromium and server; run in parallel on 4 cores they starve one another (page loads over 30 s). Every one is in the
  `[Collection(PlaywrightBrowser.CollectionName)]`, which runs alone, one class after another, and `Expect` waits 15 s. Never read a response body after the page has navigated away: use a plain
  API request.
- **A click or key before the page can take it.** A page that loads its data in `OnInitializedAsync` prerenders its buttons, and a click before the circuit is live is lost
  (the Notifications page now loads once live; `NotificationHistoryEndToEndTests` checks that the prerender has no Edit button). A key pressed while one drawer closes and the next opens (an Escape after a certificate is issued)
  finds nothing to close: wait for the state the key acts on (the new drawer visible), not for something the list shows earlier. `.pdk-sheet` also matches a sheet sliding out for 280 ms.
  The list's switch is the other case: the page behind a drawer is inert, but the browser moves focus off it only at its next frame, so an Escape on a loaded runner found the switch as its target
  and the drawer ignored it (`ConfigPagesEndToEndTests`, the sheet stayed for the 15 s). The Escape listener now acts on any target, and the test dispatches the key from the switch.
- **A cold first call.** The first request of a boot runs cold code, and a probe or client with a contract timeout of its own (the 3 s of `doctor --liveness`) gets a longer
  one in tests (`LivenessAsync`'s `timeout`), because the timeout is not what the test checks.
- **A local port prober.** On the dev machine a Node tool sends `GET /` to every new localhost port within seconds. A fake or a log that counts requests must count only what
  the proxy sent (`X-Forwarded-Proto`: `FakeAuthServer`, `BodyCountingUpstream`) or only the names the test sent (`*.test` in `AccessLogPipelineTests`). CI doesn't have it, so such a failure shows locally only.
- **Ports.** Bind port 0 and read the real one back (`TestHost.Endpoint`). If a number must be known before the bind, `TestPorts.StartOnFreePortAsync` retries the whole start with a new port; never probe, release and rebind by hand.
- **Sleeping for time.** A `Task.Delay` or `Thread.Sleep` in a test is either a wait for a signal or one of a few things that really are time, and a one-line comment beside it says which:
  a short poll step inside a bounded wait for a condition; a step of the fake clock's pump (real time for loops to run between steps, `AdvanceUntilAsync`); the pacing of a load or soak test whose subject is running for that long; a deliberately slow or hung peer
  in a test about slowness; an absence window, where nothing can signal that something did not happen (keep it short and name what would show in it); a real-time gap that cannot be faked (a real host's timers). Anything else becomes a signal (a `TaskCompletionSource` the code completes, a counter, the armed timer of a fake clock,
  a failing fake's own count) or a fake clock: a quiet period after the fact is replaced by waiting for the cause.
- **Waiting for something that arrives by an event.** Wait on the event (a `TaskCompletionSource` completed by the code, `WaitForState` in bUnit), bounded by a timeout
  that a loaded runner can't reach. Don't poll a fixed number of 50 ms steps.

## The API description

`/api/v1/openapi.json` is served from a copy of the generated document, `src/Paduraksa.Admin/OpenApi/openapi.v1.json`, embedded in the assembly. ASP.NET builds the schema of
every request and response type again for every operation, so generating it takes seconds of CPU and gigabytes of allocation. Without the copy, the first `/api/docs` visit and the
first MCP `search` of every boot would wait for that. `OpenApiSnapshotTests` fails when the copy no longer equals a fresh generation (after you add or change an
endpoint, a DTO, an enum, a description or an XML comment on one). Regenerate it, commit it with the change, and rebuild:

```sh
PADURAKSA_UPDATE_OPENAPI=1 dotnet test --project tests/Paduraksa.Tests.Integration --filter-class "*OpenApiSnapshotTests"
```

The file is the API's changelog as much as a build input: read its diff before committing it. A server run from a build made before you regenerated serves the old description.

## Third-party notices

The About page lists the open-source software the server ships with, from `THIRD-PARTY-NOTICES.json`. After you add, remove or bump a package that the server publishes, run `scripts/generate-third-party-notices.py` (the packages must be restored) and commit the JSON and the Markdown it writes; `NoticesCompletenessTests` fails, naming the script, until you do. Something the publish output carries that no package describes (a font, a bundled library) goes in `scripts/third-party-notices/extra.json`: the script stops at a static-file source or a font it has no entry for.

## The data directory

The server keeps its state in `Paduraksa:DataDirectory` (default `./data` next to the shipped `appsettings.json`, so
`src/Paduraksa.Server/bin/Debug/net10.0/data/` for the `dev` profile; set `Paduraksa__DataDirectory` to move it). It
holds the config database `paduraksa.db` and `last-good.json`, the config that was last live.

The server falls back to `last-good.json` (degraded) when the database can't be used at startup, and restores the
database from it when the database has no revisions. So to start over with an empty config, stop the server and delete
both. One data directory serves one server at a time: the server holds `run/server.lock` for its life, a second one fails to start, and `paduraksa restore` refuses while it is held.

## Database migrations

The config database schema (`ConfigDbContext` in `src/Paduraksa.Data`) comes from EF Core migrations in
`src/Paduraksa.Data/Migrations`, applied at startup by `ConfigDatabase.InitializeAsync`. After changing an entity or its
mapping, add a migration with the pinned `dotnet-ef` from the local tool manifest:

```sh
dotnet tool restore
dotnet restore
dotnet ef migrations add <Name> --project src/Paduraksa.Data --output-dir Migrations
```

Commit the tool's output as is: `.editorconfig` marks the Migrations folder as generated code, so the style rules and
`dotnet format` skip it. Review it like any other change, though. A test (`HasPendingModelChanges`) fails when the model
and the migrations disagree.

Commands that open a database (`database update`, `migrations remove`) use a scratch file in the temp directory unless
you name one after `--`, e.g. `dotnet ef database update --project src/Paduraksa.Data -- data/paduraksa.db`. Keep
`dotnet-ef` in `.config/dotnet-tools.json` on the same version as the EF Core packages in `Directory.Packages.props`.

The vault database (`VaultDbContext` in `src/Paduraksa.Vault`, `data/vault.db`) has its own migrations in
`src/Paduraksa.Vault/Migrations`, applied at startup by `IVaultLifecycle.InitializeAsync`. Add one the same way:
`dotnet ef migrations add <Name> --project src/Paduraksa.Vault --output-dir Migrations`.

If a new vault table holds a sealed value, add it to `KekRotation.RewrapAllAsync` as well: a KEK rotation, a backup and a restore
all re-wrap through it (`RewrapCoverageTests` fails until it is). A backup restores an older schema by migrating it, so a migration needs
no backup-specific step.

## Repository layout

- `src/`: the product projects (layering in [PLAN section 1](PLAN.md#1-solution-layout)), among them the four NuGet packages `Paduraksa.ProxyProtocol`, `Paduraksa.ProxyProtocol.AspNetCore`, `Paduraksa.TypedIds` and `Paduraksa.TypedIds.EntityFrameworkCore`.
- `tests/`: unit (`Paduraksa.Tests.Unit`), data (`Paduraksa.Tests.Data`), proxy hot path and end-to-end
  (`Paduraksa.Tests.Proxy`), the PROXY protocol packages' parser and Kestrel middleware (`Paduraksa.ProxyProtocol.Tests`), the typed-ID packages' runtime, generator, allocation and EF mapping tests (`Paduraksa.TypedIds.Tests`), integration (`Paduraksa.Tests.Integration`), architecture (`Paduraksa.Tests.Architecture`)
  and vault (`Paduraksa.Tests.Vault`, a key-material boundary project like the vault itself) tests.
- `bench/`: BenchmarkDotNet micro-benchmarks, the end-to-end runner and the nginx/Caddy baseline
  ([bench/README.md](../bench/README.md)).
- `spikes/`: throwaway experiments, excluded from the solution. Their findings are in [spikes/](spikes/).
- `docs/`: the site: the user guide, operating and automation pages, and the contributor pages (the plan, the design pages, this page and the spike write-ups).
