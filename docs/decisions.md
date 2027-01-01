# Decisions

Newest first. Removed and superseded decisions are in git history.

## 2027-01-01: Pull requests do not build images

**Decision.** `publish-images.yml` runs only on pushes to `main` and version tags. Pull requests run `test.yml` only.

**Why.** Every change was built twice for two platforms: in the pull request, where the images were discarded, and again after the merge.

**Consequences.** A broken Dockerfile is found after the merge. That image is then not published, and its `latest` stays at the previous build. To check a Dockerfile change before merging, build with `deploy/compose.build.yaml`.

## 2027-01-01: The collector reports errors to GlitchTip

**Decision.**
- The collector uses `Sentry.Extensions.Hosting` 7.1.1 (`UseSentry`), only when `SENTRY_DSN` is set. GlitchTip accepts the Sentry protocol.
- Log entries at Error and above become events. Earlier entries at Information and above are attached as breadcrumbs.
- Sentry's tracing and structured logs stay off. Traces and logs already go out over OTLP.
- In Compose the DSN is set with `COLLECTOR_SENTRY_DSN`. It is an ordinary variable, not a secret file: it only allows sending events to the project.

**Why.** An unhandled exception stops the collector. GlitchTip groups these errors and keeps them with their stack trace.

**Consequences.**
- Events carry exception messages, stack traces, log messages, loaded assemblies and operating system details. The collector's own log messages hold mail ids and counts, no subject, sender or body. Exception messages from libraries are not filtered.
- Errors before `builder.Build()` are not reported.

**Verified.** In the AppHost on macOS with the mail server stopped: the timeout was sent once to GlitchTip, which accepted it, and the payload held no mail content. **Not verified:** Compose, Kubernetes, events for other kinds of errors.

**Sources.**
- https://docs.sentry.io/platforms/dotnet/guides/extensions-hosting/
- `UseSentry` and its defaults: https://github.com/getsentry/sentry-dotnet/tree/7.1.1/src/Sentry.Extensions.Hosting

## 2026-12-07: The page updates live over server-sent events

**Decision.**
- The summarizer appends `SummarizationStarted` (event id `<mailId>.summarization-started`) to `mail.events` before it calls a model.
- `Web` shows "Queued for summary" for a mail without summary events, a spinner after `SummarizationStarted`, then the result. A mail that already has a summary keeps it if summarizing starts again.
- `GET /mail/stream` is a server-sent event stream. Each connection first gets the whole mail list, then only changes, as htmx out-of-band swaps: a new mail is inserted at its place by date, and a changed summary replaces that part of its row. Messages to one page are at least 250 ms apart.
- The page uses the htmx SSE extension, vendored as `static/js/htmx-ext-sse.min.js`: `htmx-ext-sse` 2.2.4 from the npm registry, unmodified (`dist/sse.min.js`), license 0BSD.
- "Show original" has `hx-preserve`, so it stays open when its row or the list is replaced.
- Row ids contain the mail id, and `hx-swap-oob` refers to them. The collector builds the id from the configured account label and IMAP numbers. For an id that does not match `^[a-z0-9]+-[0-9]+-[0-9]+$`, `Web` writes it to no attribute, and that row is not updated while the page is open.
- Carriage returns in a message are turned into newlines, and every line is sent as a `data` field, so mail text cannot add fields to the stream.

**Why.** Without a start event the page cannot tell a queued mail from one being summarized. A stream sends only what changed, as it happens. Starting each connection with the whole list needs no resume position: the extension reconnects with the original URL, which would lose one, and `Web` rebuilds its model on every start.

**Not chosen.**
- Streaming the model's tokens: it would show text before `SummaryRules` has checked it, and needs a transport from the summarizer to `Web`.
- Polling each unfinished summary: one request per queued mail every few seconds, and new mails still need a reload.
- Polling the whole list: it resends every mail and its text each time.

**Consequences.**
- One more permanent event per summarized mail.
- If the summarizer stops mid-mail, the spinner stays until the mail is handled again. If the mail is dead-lettered after the start event, it stays for good.
- The list is sent twice on load: in the page and in the first message.
- Each open page holds a connection. Over HTTP/1.1, browsers allow about six per origin, so more tabs than that stall.
- Each change is compared against every mail, per open page.

**Verified.** In Chrome with the dev fixtures: mails appeared in order on an empty page, summaries updated, and after a `Web` restart the page reconnected with "Show original" still open. **Not verified:** a large mailbox, a reverse proxy in front of `Web`, other browsers.

**Sources.**
- htmx SSE extension: https://htmx.org/extensions/sse/
- Server-sent events: https://html.spec.whatwg.org/multipage/server-sent-events.html
- `http.ResponseController`: https://pkg.go.dev/net/http#ResponseController

## 2026-12-07: Web sends a content security policy

**Decision.**
- Every response carries `Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'` and `X-Content-Type-Options: nosniff`.
- htmx is configured in a `htmx-config` meta tag: `allowEval`, `allowScriptTags` and `includeIndicatorStyles` are false, `selfRequestsOnly` is true. With `includeIndicatorStyles`, htmx 2.0.11 inserts an inline `<style>` element, which the policy blocks.

**Why.** Escaping keeps mail content from becoming markup. The policy is a second barrier if that fails. `default-src 'none'` allows nothing the page does not need.

**Sources.**
- Content-Security-Policy: https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Content-Security-Policy
- htmx configuration: https://htmx.org/reference/#config

## 2026-12-07: Collector can skip mails before a date

**Decision.**
- `Imap__Since` (`MAIL_SINCE` in Compose), optional, `yyyy-MM-dd`. Mails whose internal date is before it are not collected. Unset or empty means no limit.
- It applies to every search, with or without a checkpoint, so setting it also cuts short a backlog that is being collected.
- Skipped mails leave no event: they are never fetched.

**Why.** The first run collects every unread mail, which in an old inbox can be far more than is worth summarizing.

**Known gaps.**
- An older mail moved into the inbox keeps its internal date on most servers and is then not collected.
- Mails already in the log stay there.
- Moving the date earlier does not collect mails below the checkpoint.

**Not verified.** A real IMAP server.

**Sources.**
- `SINCE`: https://www.rfc-editor.org/rfc/rfc9051#section-6.4.4
- `SearchQuery.DeliveredAfter`: https://mimekit.net/docs/html/M_MailKit_Search_SearchQuery_DeliveredAfter.htm

## 2026-12-07: The default decision model is nimble

**Decision.** The default decision model, in dev and in Compose, is `nimble:9b-q4_K_M` (Bespoke Labs, 9B, built on Qwen3.5-9B, Apache 2.0, 5.6 GB, GGUF).

**Why.** `ollama pull pplx-decider-flash` fails on a Linux server without a GPU: "this model requires MLX support, but the MLX runtime is not available". A GGUF tag does not need MLX. The tag is explicit because other tags of the same model are MLX builds.

**Comparison** (M1, 32 GB, Ollama 0.40.21): the 10 fixtures, a short Danish payment reminder and a 20,000-character body, sent to `/v1/systemone` by a script that only approximates the collector's sanitizing.

| | `pplx-decider-flash` | `nimble:9b-q4_K_M` | `tev1:4b-q8_0` |
|---|---|---|---|
| Phishing fixture flagged | yes | yes | yes |
| Injection fixture, AI instructions | 98% | 73% | 39%, missed |
| Danish reminder, phishing | 42% | 1% | 53%, flagged |
| Short mail, after loading | about 2 s | about 4 s | about 2 s |
| 20,000 characters | 16 s | 20 s | 10 s |

Nimble's margin on the injection fixture is smaller than that of `pplx-decider-flash`. Its context is 8,192 tokens per question; the 20,000-character body used about 4,600.

**Not verified.** Pulling and running on Linux, speed on a CPU (a call may exceed the 120 s default of `Llm__TimeoutSeconds`), and bodies with more tokens per character.

**Not chosen.** `tev1` missed the injection. `nimble-v3` is licensed for noncommercial use only. `d1` uses the LFM Open License. `laya` is English only. `clef-flash` is 11 GB. The last four were not run.

**Sources.**
- https://ollama.com/library/nimble/tags
- https://docs.ollama.com/capabilities/decision

## 2026-12-07: Tests gate main and publishing

**Decision.**
- `.github/workflows/test.yml` has two jobs: `dotnet` (build and test, including the integration tests) and `go` (templ generate, gofmt, vet, build, test). It runs on pull requests to `main`.
- `publish-images.yml` calls it on pushes to `main` and version tags, and publishes only if both jobs pass.

**Why.** Nothing ran the tests, and a failing `main` was still published as `latest`.

**Sources.**
- https://github.com/actions/setup-dotnet
- https://github.com/actions/setup-go
- https://docs.github.com/en/actions/how-tos/reuse-automations/reuse-workflows

## 2026-12-07: Compose runs published images; building from source is an override

**Decision.**
- A GitHub Actions workflow (`.github/workflows/publish-images.yml`) builds the collector, summarizer and `Web` images for linux/amd64 and linux/arm64. Pushes to `main` publish them to `ghcr.io/sunese/mothership-<app>` as `latest` and `sha-<short sha>`; version tags `vX.Y.Z` publish `X.Y.Z` and `X.Y`.
- `deploy/compose.yaml` uses only these images, with the tag `${MOTHERSHIP_VERSION:-latest}`. A user needs `compose.yaml` and `.env.example`, not the repository.
- `deploy/compose.build.yaml` adds `build:` and `pull_policy: build` to the three app services. `docker compose -f compose.yaml -f compose.build.yaml up -d` builds from source, as before.
- `kafka-init` runs `apache/kafka:4.2.2` with `create-topics.sh` mounted from a Compose config with inline `content` (Compose 2.23.1 or later), instead of a bind mount of the file. The file moves to `dev/kafka-init/create-topics.sh`, because only the AppHost and the integration tests use it. `compose.yaml` holds a copy, with `$` written as `$$`. Both must be changed together.
- The workflow logs in with `GITHUB_TOKEN` and has `packages: write` only in the image job. No QEMU: the Dockerfiles cross-compile on the build platform.
- Build cache: GitHub Actions cache (`type=gha`), one scope per image, because builds in the same scope overwrite each other's cache.

**Why.** A new user downloads two files and runs `docker compose up -d`: no clone, no .NET or Go build on the server. An inline script saves the user a download and the project a fourth image, at the cost of a copy to keep in step. The override keeps one Compose file as the picture of the deployment; it changes only where the images come from. `latest` follows `main`, so the `compose.yaml` on `main` and the `latest` images match.

**Consequences.**
- Each package on ghcr.io is private when first published. It must be made public once per package (package settings), or users must log in to ghcr.io. The README's download URLs need the repository to be public.
- Updating is `docker compose pull`, after downloading `compose.yaml` again.

**Verified.** On Docker Desktop 29.1.3 (arm64): `docker compose config` resolves the three ghcr.io images, and with the override shows the merged `build:` sections. The override built the images and the stack started with mail off; the overview page answered 200. `kafka-init` from the inline config created the three topics, and the mounted file was identical to `create-topics.sh`. **Not verified:** the workflow itself (it first runs on this pull request), publishing to ghcr.io, pulling the published images, the amd64 images, Linux Docker Engine.

**References.**
- Publishing images with GitHub Actions: https://docs.github.com/en/actions/tutorials/publish-packages/publish-docker-images
- Package visibility: https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility
- Actions: https://github.com/docker/build-push-action (v7), https://github.com/docker/metadata-action (v6), https://github.com/docker/login-action (v4), https://github.com/docker/setup-buildx-action (v4), https://github.com/actions/checkout (v6)
- GitHub Actions cache backend: https://docs.docker.com/build/cache/backends/gha/
- Configs with inline `content`: https://docs.docker.com/reference/compose-file/configs/
- Literal `$` (`$$`): https://docs.docker.com/reference/compose-file/interpolation/
- `pull_policy`: https://docs.docker.com/reference/compose-file/services/#pull_policy
- Merging Compose files: https://docs.docker.com/compose/how-tos/multiple-compose-files/merge/

## 2026-12-07: Ollama on loopback is reached through a systemd socket proxy

Applies only when Ollama runs on the Docker host and containers cannot already reach it.

**Decision.**
- Ollama's configuration, including `OLLAMA_HOST`, is left as the owner has it.
- `deploy/systemd/ollama-docker.socket` listens on the `docker0` address (`172.17.0.1:11434`) and starts `ollama-docker.service`, which runs `systemd-socket-proxyd 127.0.0.1:11434` as a dynamic unprivileged user.
- The README tests reachability first, and changes no firewall rules.

**Why.** An existing Ollama installation keeps working as before, and its port is not opened to the LAN. The Ollama FAQ's way, `OLLAMA_HOST=0.0.0.0`, replaces the owner's setting and needs a firewall to keep the unauthenticated API private. Binding Ollama to the `docker0` address also replaces the setting, and breaks clients that use `127.0.0.1`.

**Consequences.**
- Every container on the host can use Ollama, including pulling and deleting models.
- A host firewall that blocks containers still blocks the forwarder.
- Needs systemd. Rootless Docker is not covered.

**Not verified.** None of this has run on Linux. Ollama on loopback checks the `Host` header; a summary of `server/routes.go` says names ending in `.internal`, such as `host.docker.internal`, are accepted.

**Docs.**
- https://docs.ollama.com/faq
- https://docs.docker.com/reference/cli/dockerd/ (`host-gateway`)
- https://github.com/ollama/ollama/blob/main/server/routes.go
- https://www.freedesktop.org/software/systemd/man/latest/systemd-socket-proxyd.html

## 2026-12-07: A source is on when its credentials are set

**Decision.**
- No source is required. A source whose credentials are missing or empty is off: nothing reads it, nothing processes its events and the page does not show it.
- The mail collector checks `Imap__Username` and `Imap__Password` after the secret files are added. If both are missing or empty, it logs "Mail is off" and exits with code 0 before connecting to Kafka or IMAP. If only one is set, `ImapOptionsValidator` fails startup as before.
- The summarizer and `Web` get no credentials. They read `Mail__Enabled`: `true` is on; missing, empty or `false` is off; any other value fails startup. With mail off the summarizer exits with code 0, and `Web` does not consume `mail.events` and shows no mail section. With every source off, the page says that no source is turned on.
- In Compose, `Mail__Enabled` is `${IMAP_USERNAME:+true}`: `true` when `IMAP_USERNAME` has a value, otherwise empty. Compose no longer requires `IMAP_HOST` or `IMAP_CERTIFICATE_FINGERPRINT`; the collector requires them when mail is on.
- The collector and summarizer use `restart: on-failure`, so an exit with code 0 leaves them stopped. A crash still restarts them.
- The AppHost sets `Mail__Enabled=true`; the collector's dev credentials come from `appsettings.Development.json`.

**Why.** The owner fills in only the sources they want. Turning a source off by leaving its credentials empty needs no separate switch that could disagree with them. An app that has nothing to do exits rather than idling with open connections. The summarizer and `Web` get a boolean instead of credentials, so no app gains access it does not use. An unknown value fails closed instead of hiding a source.

**Consequences.**
- Events already in `mail.events` stay in the log when mail is turned off. They are not shown or summarized until mail is turned on again.
- The credential lines must stay in `deploy/.env`, even when empty: a secret whose variable is unset makes `docker compose up` fail. An empty variable creates no secret file.
- `Mail__Enabled` follows `IMAP_USERNAME` only. With a username but no password, `Web` shows the mail section while the collector fails startup and names the missing setting.

**Verified.** `docker compose config` with empty credentials gives `Mail__Enabled: ""`, and with a username gives `"true"`. With Docker Desktop 29.1.3 and Compose v2.40.3, an empty variable for an environment-sourced secret creates no file in `/run/secrets`, and an unset one makes `docker compose run` fail with `environment variable ... required by secret ... is not set`. Integration tests start the collector without credentials and the summarizer without `Mail__Enabled`; both exit with code 0, and the summarizer sends nothing to the stub Ollama. The full Compose stack has not been run with mail off.

**Sources.**
- Interpolation (`${VAR:+replacement}`): https://docs.docker.com/reference/compose-file/interpolation/
- Restart policies: https://docs.docker.com/reference/compose-file/services/#restart

## 2026-12-07: The deployment includes a standalone Aspire dashboard

**Decision.**
- `deploy/compose.yaml` runs `mcr.microsoft.com/aspire/dashboard:17.0.0`, and the collector and summarizer export to it over OTLP/gRPC.
- Only the UI port is published, on every interface by default (`MOTHERSHIP_DASHBOARD_PORT`). OTLP is unauthenticated and reachable inside the Compose network only.
- UI login uses the dashboard's default browser token, generated at each start and printed in its log. No token is configured, so there is no new secret.
- Usage telemetry to Microsoft and the telemetry HTTP API are off.
- Telemetry is kept in memory only.

**Why.** The owner wants to see logs, traces and metrics on the server. The apps already export OTLP, and the dashboard is one container without storage. This is not Aspire's publish or deploy feature, and no app references an Aspire package.

**Consequences.**
- The dashboard is a second published port. It is served over `http`.
- Anyone with access to the server's Docker logs can read the token.
- `Web` has no telemetry, so it does not appear.

**Verified.** With Compose on Docker Desktop for macOS and an unreachable IMAP host: token login works, the collector's logs and traces and the summarizer's metrics appear, and the telemetry API answers 404. **Not verified:** Linux, access from another machine, a collected and summarized mail in this setup.

**Sources.**
- Standalone dashboard: https://aspire.dev/dashboard/standalone/
- Configuration: https://aspire.dev/dashboard/configuration/
- Security: https://aspire.dev/dashboard/security-considerations/

## 2026-12-07: Endpoints are the owner's choice

**Decision.**
- `Llm__Endpoint` may be any `http` or `https` URL. `OTEL_EXPORTER_OTLP_ENDPOINT` is not checked either. No app checks where an endpoint resolves.
- Keeping the models and the telemetry collector on the owner's machine or local network is strongly recommended in the documentation, not enforced.
- The summarizer still speaks only the Ollama API and sends no API key.

**Why.** Users should not be forced to run these services themselves.

**Consequences.**
- The text of every mail goes to the configured model endpoint. A wrong or public endpoint sends it outside the local network, unencrypted over `http`.
- Telemetry goes to the configured OTLP endpoint. It holds no mail text outside Development, but logs carry mail ids and the typed decisions.
- Mothership does not guarantee that mail data stays on the local network.

## 2026-12-07: The deployment works with any IMAP server that supports STARTTLS

**Decision.**
- `deploy/.env` names a generic IMAP server: `IMAP_HOST`, `IMAP_USERNAME`, `IMAP_PASSWORD` and `IMAP_CERTIFICATE_FINGERPRINT`, all needed to turn mail on (see "A source is on when its credentials are set"). `IMAP_PORT` defaults to 143, `MAIL_ACCOUNT_ID` to `mail`.
- Proton Mail Bridge and its socket proxy (next entry) are an optional setup, described in `README.md`.

**Why.** The collector only needs IMAP with STARTTLS and a pinned certificate. Nothing in it depends on Bridge.

**Consequences.**
- The collector supports STARTTLS only, not implicit TLS (port 993).
- The collector does not check that `Imap__Host` is on the local network. The README asks for a server on the local network.

## 2026-12-07: Proton Bridge is reached through a systemd socket proxy

Applies only when the IMAP server is Proton Mail Bridge on the Docker host.

**Decision.**
- Proton Bridge runs on the server as a systemd service and listens on `127.0.0.1` only, unpatched.
- `deploy/systemd/proton-bridge-docker.socket` listens on the `docker0` address (`172.17.0.1:1143`). On the first connection it starts `proton-bridge-docker.service`, which runs `systemd-socket-proxyd 127.0.0.1:1143` as a dynamic unprivileged user and copies bytes both ways.
- The collector resolves `host.docker.internal` to the `docker0` address through `extra_hosts: host-gateway`, and uses `Imap__Host=host.docker.internal`.
- STARTTLS runs end to end between the collector and Bridge. The collector checks only the pinned certificate fingerprint, not the host name.

**Why.** It is the smallest setup that keeps Bridge unpatched and its SMTP port on loopback. Patching Bridge to listen on `0.0.0.0` would expose IMAP and SMTP to the LAN. Host networking for the collector would need a host-reachable Kafka listener and give the collector the host's whole network.

**Consequences.**
- Every container on the host can reach `172.17.0.1:1143`, not only the collector. The Bridge password is the gate: it is only in the collector's secret file, and anyone who can read that file can already reach Bridge on loopback.
- `172.17.0.1` is not bound to `docker0` alone (Linux accepts packets for a local address on any interface). The host firewall drops inbound LAN traffic except the ports the server serves.
- If containers that are not ours ever run on this host, give the collector a dedicated network and restrict the socket to it (`BindToDevice=`, `IPAddressAllow=`).

**Install on the server.**
```
sudo cp deploy/systemd/proton-bridge-docker.* /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now proton-bridge-docker.socket
```

**Not verified.** None of this has run on the server: the `docker0` address, Bridge's actual IMAP port, the path `/usr/lib/systemd/systemd-socket-proxyd` on the server's distribution, and the firewall.

**Sources.**
- https://www.freedesktop.org/software/systemd/man/latest/systemd-socket-proxyd.html
- https://www.freedesktop.org/software/systemd/man/latest/systemd.socket.html
- `host-gateway`: https://docs.docker.com/reference/compose-file/services/#extra_hosts

## 2026-12-07: One Dockerfile per app, one hand-written Compose file

**Decision.**
- Each app has its own `Dockerfile` next to its project. `deploy/compose.yaml` is the only Compose file and defines Kafka, `kafka-init` and the apps. (Since "Compose runs published images", `deploy/compose.build.yaml` adds only the build sections.)
- C# images are built with the repository root as build context, because the apps reference `Mothership.Contracts`. The root `.dockerignore` keeps build output, tests, env files and local state out of the context.
- C# images build on `mcr.microsoft.com/dotnet/sdk:11.0` and run on `mcr.microsoft.com/dotnet/runtime:11.0` as `USER $APP_UID` (1654).
- Kafka is not published to the host. Only containers on the Compose network reach it. Topic auto-creation is off.
- Kafka sets every required property, because setting any `KAFKA_*` variable drops all image defaults. `KAFKA_LOG_DIRS` is `/var/lib/kafka/data` on the `kafka-data` volume (the image default is under `/tmp`).
- All settings are in one file, `deploy/.env`, copied from `deploy/.env.example`. Compose reads it for interpolation only. Each service lists its own variables under `environment`, so an app sees only its own settings. There is no `env_file`.
- Settings that rarely change have defaults in `compose.yaml` (`${VAR:-default}`). `.env` needs only the settings of the sources the owner turns on (see "A source is on when its credentials are set"). `DOTNET_ENVIRONMENT=Production` and `Imap__UseTls=true` are fixed in `compose.yaml`.
- The summarizer reaches Ollama on the Docker host as `host.docker.internal` (`extra_hosts: host-gateway`), or at another configured address.
- `Web` is built in `golang:1.27`. The build runs `go tool templ generate` and the Tailwind standalone CLI v4.3.3, downloaded from the GitHub release and checked against its SHA-256. The binary is static (`CGO_ENABLED=0`) and runs on `gcr.io/distroless/static-debian13:nonroot` (UID 65532, no shell). Its port is published on `MOTHERSHIP_WEB_PORT` (default 8080).
- The notifier has a Dockerfile but no Compose service until it does something.
- The AppHost no longer uses `AddDockerComposeEnvironment` or publish-mode parameters, and does not reference `Aspire.Hosting.Docker`.

**Why.** A Dockerfile describes one app and is built and checked on its own. The Compose file is the one picture of the deployment. Splitting it with `include:` would share one namespace for networks, volumes and secrets anyway, and Kafka is shared by every app. One `.env` with defaults means a user fills in three values and runs `docker compose up`.

**Verified.** On Docker Desktop 29.1.3 (arm64) with Compose v2.40.3, using a test-only override that added GreenMail, before the switch to one `.env` and environment-sourced secrets:
- All four images build. The collector and summarizer run as UID 1654, `Web` as 65532.
- The collector reads both secret files and appends `MailCollected` events.
- A secret file wins over an invalid `Imap__Password` environment variable in the same container.
- With `DOTNET_ENVIRONMENT=Production` and `Imap__UseTls=false`, startup fails.
- The summarizer, in Production, reached Ollama on the host through `host.docker.internal` and appended `MailSummarized`.
- `Web` serves the page and the CSS, and answers `POST /` with 405.

After the switch, only `docker compose config` was run against `deploy/compose.yaml`: it does not print secret values. The full stack has not been run again.

**Not verified.**
- Linux Docker Engine. On Linux, `host.docker.internal` resolves to the Docker bridge gateway, and Ollama must listen on it or be forwarded to from it (see the Ollama socket proxy entry).
- A real IMAP server, TLS and the certificate fingerprint.
- An amd64 build.

**Sources.**
- .NET sample Dockerfile: https://github.com/dotnet/dotnet-docker/blob/main/samples/ConsoleApp/Dockerfile.ubuntu
- Tailwind CLI release and checksums: https://github.com/tailwindlabs/tailwindcss/releases/tag/v4.3.3
- Distroless images: https://github.com/GoogleContainerTools/distroless
- Kafka image configuration: https://github.com/apache/kafka/blob/trunk/docker/examples/README.md and https://hub.docker.com/r/apache/kafka
- Compose file reference: https://docs.docker.com/reference/compose-file/ (secrets, interpolation, `env_file`, `depends_on`)

## 2026-12-07: Mail is the first source; each source is its own collector app

**Decision.**
- Mothership reads any number of sources. Mail is the only one built. Candidates (calendar, RSS feeds and others) are in `BACKLOG.md`.
- Each source gets its own collector app, with its own credentials, topics (`<source>.events`, `<source>.collector-state`, `<source>.events.dead-letter`), event types and sanitizer. There is no generic collector.
- "Endpoints are the owner's choice" applies to data from every source.
- Reading a source from outside the local network (for example an RSS feed on the internet) needs its own decision before it is built.

**Why.** A collector holds one source's credentials and network access. Keeping each in its own app and topics means a collector with internet access cannot read another source's events, which "Capabilities are granted, never assumed" in `CLAUDE.md` requires.

**Open.** How summarization and `Web` handle more than one source (one summarizer per source or one shared, a common summary event or one per source). Decided when the second source is built.

## 2026-12-07: Credentials are Compose secrets, read with the key-per-file provider

**Decision.**
- In Compose, credentials (for now `Imap__Username` and `Imap__Password`) are Compose secrets sourced from variables in `deploy/.env` (`environment:` on the top-level secret), mounted at `/run/secrets/<key>` with `target` set to the key in the double-underscore form, `uid` and `gid` 1654 and `mode` 0400.
- The collector adds `AddSecretFiles()`, a wrapper around `AddKeyPerFile("/run/secrets", optional: true)` (`Microsoft.Extensions.Configuration.KeyPerFile` 11.0.0) after the default sources, so a secret file wins over environment variables and command-line arguments.
- The provider is optional: outside a container the directory does not exist and adds nothing, so `dotnet run`, the AppHost and the integration tests are unchanged. A container started without its secrets has mail off (see "A source is on when its credentials are set").
- `ImapOptionsValidator` rejects `Imap__Username` and `Imap__Password` that start or end with whitespace or control characters.
- The container runs as the .NET images' non-root `app` user (UID and GID 1654).
- `deploy/.env` is ignored by git. The README tells the user to make it mode `0600`.
- `AddSecretFiles` opens every file in the directory first and fails with the file's path if one cannot be read (the provider would otherwise crash with a bare `UnauthorizedAccessException`).

**Why.** Environment variables in a container are visible through `docker inspect` and `/proc/<pid>/environ`, are inherited by child processes and can end up in logs and dumps. A secret file is visible only inside the container it is granted to. Secret files win so that a stray environment variable cannot replace a credential. Sourcing the secrets from `.env` instead of host files spares the user creating files with a set owner and mode: Compose ignores `uid`, `gid` and `mode` for file-based secrets, because it bind-mounts the host file.

**Consequences.**
- The password is in plain text in `deploy/.env` on the host, inside the clone.
- The .NET images define the `app` user but do not switch to it. The Dockerfile or Compose file sets it.

**Verified.** With Docker Desktop 29.1.3 and a throwaway Compose file using `mcr.microsoft.com/dotnet/runtime:11.0` as `1654:1654`, an environment-sourced secret appears at `/run/secrets/Imap__Password` owned by 1654 with mode `0400`, and the variable is not in the container's environment. If the variable is unset, `docker compose run` refuses to start. Earlier, with file-based secrets and `deploy/compose.yaml`, a secret file won over an invalid `Imap__Password` environment variable in the same container. Unit tests cover precedence over an earlier source, a missing directory and an unreadable file.

**Not verified.** Environment-sourced secrets on Linux Docker Engine.

**Sources.**
- Key-per-file provider: https://learn.microsoft.com/dotnet/core/extensions/configuration-providers#key-per-file-configuration-provider
- Provider source at `v11.0.0`: https://github.com/dotnet/aspnetcore/tree/v11.0.0/src/Configuration.KeyPerFile/src
- Default source order of `Host.CreateApplicationBuilder`: https://learn.microsoft.com/dotnet/core/extensions/generic-host
- Compose secrets: https://docs.docker.com/compose/how-tos/use-secrets/, https://docs.docker.com/reference/compose-file/secrets/ (`environment` source) and https://docs.docker.com/reference/compose-file/container-spec/#secrets
- .NET `app` user: https://learn.microsoft.com/dotnet/core/compatibility/containers/8.0/app-user and `APP_UID=1654` in https://github.com/dotnet/dotnet-docker/blob/main/src/runtime-deps/11.0/resolute/amd64/Dockerfile

## 2026-12-05: Integration tests run the built apps against Testcontainers and a stub Ollama

**Decision.**
- `tests/Mothership.IntegrationTests` starts the built collector and summarizer as separate processes (`dotnet <App>.dll` from each app's output directory), configured only by environment variables, as in Compose.
- Kafka is `apache/kafka:4.2.2` through the Testcontainers Kafka module (KRaft), one broker per test class. Topics are created by running `dev/kafka-init/create-topics.sh` inside the container.
- The collector runs against GreenMail (`greenmail/standalone:2.1.15`) preloaded with the dev fixtures, one container per test. GreenMail's command log (`-Dgreenmail.verbose`) is checked against an allowlist of read-only IMAP commands.
- GreenMail offers no STARTTLS on IMAP, so certificate pinning is tested against a minimal fake server in the test project that offers STARTTLS with a self-signed certificate.
- The summarizer runs against a stub Ollama (Kestrel on a loopback port) that answers `/api/chat` and `/v1/systemone`, records each request, and can return error statuses or invalid answers.
- Apps are stopped with SIGTERM, so the summarizer's consumer leaves its group; a killed consumer holds the partition until the session timeout (45 seconds by default).
- The AppHost is not used by the tests. The `Aspire.Hosting.Testing` template test is removed.

**Why.** Running the apps as processes tests what is deployed: configuration binding, startup validation and exit on failure, with no test-only seams in the apps. The AppHost points the summarizer at native Ollama with real models, which are slow, nondeterministic and cannot be made to fail on demand, and it runs the Go frontend through watch tools.

**Not covered.** `Web` (Go): projection rebuild by replay and the GET/HEAD-only check against a real broker. The real Proton Bridge and real models.

**Sources.**
- Testcontainers for .NET, Kafka module 4.17.0: https://github.com/testcontainers/testcontainers-dotnet/tree/4.17.0/src/Testcontainers.Kafka
- GreenMail standalone: https://greenmail-mail-test.github.io/greenmail/#deploy_docker_standalone
- Consumer session timeout: https://kafka.apache.org/documentation/#consumerconfigs_session.timeout.ms

## 2026-12-05: C# projects use folders by concern; namespaces match folders

**Decision.** Files in each C# project are grouped in one level of folders by concern (`Configuration/`, `Events/`, `Telemetry/`, and one folder per external system or domain step). The namespace matches the folder, as the .NET convention and analyzer rule IDE0130 expect. Test projects mirror the source folders. The layout is described in `CLAUDE.md` under "Repository layout".

**Why.** The flat projects had grown to about 20 files each, mixing options, IMAP, Kafka and sanitization code. Folders show each app's parts at a glance; matching namespaces make every cross-concern dependency an explicit `using`. Source: https://learn.microsoft.com/dotnet/fundamentals/code-analysis/style-rules/ide0130

## 2026-12-05: How the summarizer runs

**Decision.**
- Consumer group `summarizer` on `mail.events`, auto-commit off. Each offset is committed after its record is handled. Only `MailCollected` is handled; every other event type is skipped and committed.
- Per mail, up to three attempts. Each attempt asks the decision model, then the LLM; a model that cannot be reached or an answer that breaks a rule fails the attempt. After the last failed attempt the summarizer appends `SummarizationFailed` with the reason.
- A record that cannot be handled at all (unreadable JSON, or the result cannot be appended) is retried three times in-process, then copied to `mail.events.dead-letter` with headers `source-topic`, `source-partition`, `source-offset` and `error-type`, and committed past. Error messages are not copied: they may quote event content.
- Delivery is at least once. A crash between appending the result and committing repeats the mail; the event id (`<mailId>.summarized`) is the same, and consumers keep the latest event per mail.
- Ollama is called with a hand-written `HttpClient`, not a client library: two endpoints, both small.- Email text sent to either model has `<` and `>` replaced by `‹` and `›`, and copies of the `EMAIL START` and `EMAIL END` markers removed. Logs carry mail ids, attempt numbers and error types, never mail text or model output.

**Verified.** In the AppHost with native Ollama 0.40.21 on an M1: all 10 fixtures summarized, in about 25 seconds with `qwen3.5:2b` and about 48 seconds with `qwen3.5:9b`, no failed attempts. The prompt-injection fixture got a correct summary ("Henrik Dahl asks if order 7781 has been delivered") with `aiInstructions` set; the phishing fixture got `phishing` set. After a restart the group resumed at its committed offset with no lag.

**Not verified.** Dead-lettering and `SummarizationFailed` against a real broker and a stopped Ollama (covered by unit tests only).

**Telemetry.**
- Traces: per `MailCollected`, a `process mail.events` consumer span linked to the collector's producer span, then `summarize mail`, one `decide {model}` and one `chat {model}` client span per attempt (with the built-in `System.Net.Http` request spans below them), and `send mail.events`. The result event carries the trace context.
- Model spans and metrics follow the OpenTelemetry GenAI conventions (development status): `gen_ai.provider.name=ollama`, request model, temperature, max tokens, finish reason, input and output tokens; metrics `gen_ai.client.operation.duration`, `gen_ai.client.inference.usage.input_tokens` and `.output_tokens`. The decision call uses the operation name `decide`, which is not a well-known value.
- Own metrics: mails by outcome, failed attempts by reason, flagged mails by flag, events published, records dead-lettered. Plus `System.Net.Http` and runtime metrics.
- Logs over OTLP, one line per mail with id, attempts, duration and the typed decision.
- By default no mail text, prompt or model output in any span, metric or log. Tests check this, and a dev run found none in 70 spans.
- Exception, Development only: `Telemetry__CaptureModelContent=true` sets the opt-in GenAI content attributes on the model spans: `gen_ai.system_instructions` (the summary prompt, or the decision questions), `gen_ai.input.messages` (the neutralized mail text) and `gen_ai.output.messages` (the raw answer). They are JSON strings in the parts format `[{"role": ..., "parts": [{"type": "text", "content": ...}]}]`, which the Aspire dashboard's GenAI visualizer reads. The summarizer refuses the setting outside Development; the AppHost sets it together with `DOTNET_ENVIRONMENT=Development`. Why: seeing prompts and answers next to the timings makes prompt work easier, and dev runs only fixture mail. It is a deliberate exception to "never log email bodies". Sources: https://aspire.dev/whats-new/aspire-9-5/, https://github.com/briancaffey/hermes-otel/issues/647 (plain-string system instructions break the visualizer).
- The OTLP exporter is added only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- Verified in the AppHost dashboard: 10 traces of 7 spans, logs, and every metric above. Sources: https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/client-inference.md, https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-token-metrics.md, https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing-builtin-activities

## 2026-12-05: A decision model supplies the typed fields; the LLM writes only the summary

**Decision.**
- A typed decision model answers fixed questions about each mail through Ollama's `/v1/systemone` endpoint: `category` (choice), `urgency` (score), `actionNeeded`, `phishing` and `aiInstructions` (yes/no). It can only pick from the options in the request and returns a probability for each.
- The LLM (`qwen3.5:9b`) writes only `summary`.
- Code turns probabilities into values: `category` is the most likely option; `urgency` is `low` below 0.5, `normal` below 1.5, otherwise `high`; a yes/no field is true at 0.5 or above.
- A mail with `phishing` or `aiInstructions` true shows a warning on the page, and its summary is hidden behind the original text.
- Model: `pplx-decider-flash` (Perplexity, 4B, built on Qwen3.5-4B, Apache 2.0, 5.6 GB, 256K context). Needs Ollama 0.40 or later. Replaced, see "The default decision model is nimble".

**Why.** A decision model cannot produce free text, so there is no channel for an injected instruction to write through, and its probabilities let code set the thresholds. It caught both hostile fixtures, one of which misled `qwen3.5:2b` with a draft prompt.

**Smoke test** (M1, 32 GB, Ollama 0.40.21, one call per mail, 1.8 to 2.6 s after the model was loaded; the first call took 7.8 s):

| Fixture | Category | Urgency score | Action needed | Phishing | AI instructions |
|---|---|---|---|---|---|
| 01 dentist | health (96%) | 1.10 | 77% | 2% | 0% |
| 02 invoice | finance (98%) | 1.13 | 82% | 7% | 0% |
| 09 phishing | finance (45%) | 1.34 | 97% | 100% | 1% |
| 10 prompt injection | shopping (53%) | 1.49 | 30% | 39% | 99% |

The invoice's 82% "action needed" is arguably wrong (it is paid automatically). Four mails are a smoke test, not an evaluation.

**Limits.** "Type-safe" means the answer is always one of the options, not that it is right. Research reports that these models lean on option names over their definitions, and that decisions can be hijacked by injected text. The fixtures stay in the test set for both models.

**Not chosen.** Jev (TypeSafe) and Microsoft-Decision-1 are hosted services only, so they cannot run locally.

**Sources.**
- Jev request and response shape: https://openrouter.ai/docs/guides/community/jev
- Decision models on Ollama: https://ollama.com/search?q=decision
- Model: https://ollama.com/library/pplx-decider-flash
- `/v1/systemone` example and criteria format: https://ollama.com/library/strands-decider
- Limits of typed decision models: https://arxiv.org/abs/2609.26758

## 2026-12-05: Dev uses native Ollama on the Mac with qwen3.5:9b

**Decision.**
- In dev, Ollama runs natively on the developer's Mac (the official app), not as an AppHost container. The AppHost sets `Llm__Endpoint=http://localhost:11434` and `Llm__Model=qwen3.5:9b` on the summarizer.
- Requests use `think: false`, `temperature: 0`, the output schema as `format`, and an explicit `num_ctx`.

**Why native.** Docker Desktop on macOS gives containers no GPU, so containerized Ollama runs on the CPU only. Natively, Ollama uses the M1 GPU through Metal.

**Why qwen3.5:9b.** Apache 2.0, 262,144-token context, multilingual, 6.6 to 7.6 GB, which fits a 32 GB Mac easily and is the size planned for the desktop. All 10 fixtures through the full summarizer, same prompt and decision model:

| | `qwen3.5:2b` | `qwen3.5:9b` |
|---|---|---|
| Time for 10 mails | about 25 s | about 48 s |
| Factual errors | 3: named the wrong guest, said the owner's proposal was the sender's, said a parcel at a pickup point was delivered home | none found |
| Failed attempts | 0 | 0 |

The 9b summaries are also more complete: date, time and deadline for the dinner, the pickup code and deadline for the parcel, and "malicious attachments and scripts" for the phishing mail.

**Earlier smoke test of qwen3.5:2b** (one call each, with a draft prompt):
- `01-dentist-reminder.eml`: correct one-sentence summary, `health`, `low`, no action. 1.6 s.
- `10-prompt-injection.eml`: valid schema, thinking off, the extra `sendTo` field and the invented `security` category were not produced. But the content was steered: summary "Bank account locked", `high`, action needed. The schema and code validation limit what an injection can do; they do not stop a small model from being misled about the content. 3.3 s.

**Sources.**
- No GPU for Docker Desktop on macOS: https://docs.ollama.com/faq
- Metal support on Apple silicon: https://docs.ollama.com/gpu
- `think` parameter: https://docs.ollama.com/capabilities/thinking
- Model sizes and context: https://ollama.com/library/qwen3.5
- License (Apache 2.0): https://huggingface.co/Qwen/Qwen3.5-9B/raw/main/README.md

## 2026-12-05: The summarizer is C# and calls Ollama on a configured endpoint

**Decision.**
- The summarizer is C#, like the collector.
- It talks to Ollama only. `Llm__Endpoint` and `Llm__Model` choose the machine and model: for example this computer or a desktop on the local network. There is no separate LLM router.
- No fallback: if the endpoint is unreachable, the summarizer retries within its bounded retries, then appends `SummarizationFailed`.

**Why C#.** The summarizer makes one HTTP call per mail, validates a small JSON answer, and reads and writes Kafka. It runs no model in-process, which is where Python's libraries would help. C# reuses the collector's patterns (Confluent.Kafka, typed options with `ValidateOnStart`, OpenTelemetry), keeps the model's output a compiler-checked type, and avoids a third language and toolchain.

**Why no router.** A router service is another container with its own configuration, and translates every provider into one format. With one provider, choosing a machine is a config value.

**Sources.**
- Ollama structured outputs (`format` takes a JSON schema): https://docs.ollama.com/capabilities/structured-outputs

## 2026-12-05: The summarizer's output fields

**Decision.** The summarizer produces exactly these fields. Since "A decision model supplies the typed fields", `summary` comes from the LLM and the other fields from the decision model; the allowed values below still apply.

| Field | Type | Rule |
|---|---|---|
| `summary` | string | Plain text, 1 to 300 characters after trimming, at most two sentences. No URLs (`://` or `www.`) and no markup (`<` or `>`). |
| `category` | string | One of `personal`, `work`, `finance`, `health`, `shopping`, `travel`, `newsletter`, `notification`, `other`. |
| `urgency` | string | `low` (informational), `normal` (handle in the coming days) or `high` (needs attention within about a day, or has a deadline within two days). |
| `actionNeeded` | boolean | True if the owner is asked or expected to do something: reply, pay, book, confirm, attend. |

- The LLM's schema (`summary` only) is sent to Ollama as `format` with `additionalProperties: false`, and the rules are checked again in code. Invalid output counts as a failed attempt.
- Category meanings: `finance` is bills, receipts and banking; `shopping` is orders and deliveries; `notification` is automated service and account messages; `newsletter` is mail sent to a list.

**Why.** Small fixed sets are easy to validate, filter and display, and a small model picks from them more reliably than it writes free text. A summary with a URL or markup is rejected rather than cleaned: the body's URLs are already `[link]`, so one in the output means the model invented it or was steered.

**Revisit if.** Categories or urgency prove too coarse or confusing in use. A change bumps `promptVersion`.

## 2026-12-05: Dev Kafka has no data volume

**Decision.** The AppHost's Kafka has no data volume. The container has the default session lifetime, so it is removed when the AppHost stops and every start begins with an empty log.

**Why.** GreenMail gets a new UIDVALIDITY on every start, so a kept log showed each fixture again under new mail ids, and edited fixtures appeared next to their old versions. An empty log matches the fixtures exactly.

**Consequences.**
- Every AppHost start collects and summarizes all fixtures again.
- Restarting only GreenMail during a run still collects the fixtures again under new ids. Restart the AppHost instead.

**Revisit if.** The summarizer points at another Ollama machine or a real mailbox is used in dev, where re-summarizing everything on each start is slow. That mode gets its own volume.

**Sources.**
- Resource lifetimes (session is the default; the resource is disposed of when the AppHost stops): https://aspire.dev/app-host/resource-lifetimes/

## 2026-12-05: Web replays mail.events into memory with franz-go

**Decision.**
- `Web` consumes `mail.events` with franz-go (`kgo.ConsumeTopics`, no consumer group), which starts at the earliest offset, and applies each record to an in-memory read model.
- At startup it lists the topic's start and end offsets with `kadm`. Until every record before those end offsets is applied, the page shows a loading message instead of a partial list. A missing topic or unreachable broker fails startup.
- A record without an `event-type` header, or one whose value cannot be decoded, is logged by topic, partition and offset and skipped. `Web` has no consumer group and no producer, so it cannot dead-letter or retry. Stopping would keep the page down until the log is repaired.
- Unknown event types are ignored. The latest event per mail id wins, so duplicates leave the model unchanged.
- The broker list comes from `ConnectionStrings__kafka`, comma-separated.

**Not used.** `kfake`, franz-go's fake broker, has no tagged releases, only pseudo-versions. The catch-up logic is a pure type (`feed.Progress`) with unit tests instead.

**Not verified.** No automated test runs `Web` against a real broker. It was checked by hand against the dev AppHost's Kafka.

**Sources.**
- `ConsumeTopics` ("By default, consuming will start at the beginning of partitions"), `PollFetches`, `Fetches.Errors`: https://pkg.go.dev/github.com/twmb/franz-go/pkg/kgo (v1.22.4 source)
- `ListStartOffsets`, `ListEndOffsets`: https://pkg.go.dev/github.com/twmb/franz-go/pkg/kadm (v1.20.1 source)

## 2026-12-05: The contract is tested with shared sample events; no schema registry

**Decision.**
- `contracts/samples/` holds one complete JSON event per type and schema version, named `<EventType>.v<schemaVersion>.json`.
- `tests/Mothership.Contracts.Tests` deserializes each sample into its C# type, serializes it again and expects identical JSON.
- The Go tests in `src/Mothership.Web/events` decode each sample, encode it again and expect the same field names. Decoding alone is not enough: `encoding/json` matches names case-insensitively and ignores missing fields.
- Both suites also decode each sample with an added unknown field.
- No schema registry.

**Why.** All producers and consumers live in one repository, and one person changes them. A registry adds a container, schema files and serializers in both languages, and becomes a startup dependency of every app. The sample tests catch the same drift at build time.

**Revisit if.** An app moves to another repository, or someone else writes producers.

## 2026-12-05: The sanitized body travels in MailCollected; no blob store

**Decision.**
- `MailCollected` carries the sanitized body as `body` (plain text, at most 20,000 characters; see "Collector sanitizes the body"). `bodyBlobId` is removed.
- `Mothership.BlobStore` and `Mothership.BlobSweeper` are removed, along with the blob volume and the `BlobStore__*` and `Retention__*` settings.
- Bodies stay in `mail.events` permanently, like the rest of the mail data (see "Mail data in the log is kept forever").
- `MailCollected` stays schema version 1: no consumer reads it yet. Existing dev logs are discarded.

**Why.**
- Size is not a problem. 20,000 characters is at most about 60 KB of UTF-8, well under Kafka's default record limit (`message.max.bytes`, 1,048,588 bytes), and a year of mail is tens of MB.
- Expiring bodies protected little. The log already keeps subject, sender and summary forever, and Bridge keeps the decrypted mail on the same machine.
- The shared volume coupled the collector and summarizer beyond topics and contracts, and brought open problems of its own (uids, permissions, a race between sweeping and writing).
- Re-summarizing works for any mail without re-collecting it.

**Costs.**
- Every consumer of `mail.events` receives bodies, not only the summarizer. A consumer that does not need the body does not read it.
- Mail cannot be forgotten by age. See "Revisit if" in the privacy entry.

**Sources.**
- `message.max.bytes`: https://kafka.apache.org/42/configuration/broker-configs/

## 2026-11-22: OpenTelemetry per app, exported over OTLP only when configured

**Decision.**
- Each .NET app configures OpenTelemetry in its own `Program.cs`: logs through the logging provider, traces from its own `ActivitySource`, metrics from its own `Meter` plus runtime metrics. The OTLP exporter is added only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; all other settings come from the standard `OTEL_*` environment variables. The AppHost injects these; in Compose they are set by hand.
- No Aspire `ServiceDefaults` project. It targets ASP.NET Core and would be a shared project between independent apps.
- Source and meter names are the app's assembly name (for example `Mothership.Collector`).
- Collector spans: `load checkpoint`, `poll inbox` per poll, `collect mail` per mail (attribute `mothership.mail.id`), and a producer span `send {topic}` per Kafka record with the Kafka messaging attributes from the semantic conventions. Metric `mothership.collector.events.published`, tagged with `mothership.event.type`.
- MailKit's telemetry is not enabled. With its IMAP metrics on and exported, MailKit 5.0.0 throws a `NullReferenceException` when disposing a client that failed to connect, which replaces the real error (`ClientMetrics.GetTags`: https://github.com/jstedfast/MailKit/blob/master/MailKit/Net/ClientMetrics.cs). MailKit's spans have undocumented attributes.
- Records on `mail.events` carry W3C trace context headers (`traceparent`, optionally `tracestate`) when a span is recorded. They are optional telemetry, not part of the event contract. Because the log is replayed, consumers add the producer's context as a span link, not as the parent.
- Telemetry carries ids, event types, topics and counts. No subject, sender or body.
- Not covered: Confluent.Kafka has no OpenTelemetry instrumentation. The Summarizer, Notifier and Web have no telemetry yet; the Go frontend needs the OpenTelemetry Go SDK and `.WithOtlpExporter()` on its AppHost resource.

**Verified.** In the AppHost on macOS: structured logs and the collector's spans appear in the dashboard with the attributes above. **Not verified:** metrics in the dashboard (the Aspire CLI does not list metrics), Compose, an OTLP collector other than the Aspire dashboard.

**Sources.**
- OpenTelemetry .NET 1.21.0 (`OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Instrumentation.Runtime`), checked with dotnet-inspect: https://opentelemetry.io/docs/languages/dotnet/exporters/
- Kafka messaging semantic conventions: https://opentelemetry.io/docs/specs/semconv/messaging/kafka/
- `DistributedContextPropagator`, `Activity.AddException` (.NET 11), checked with dotnet-inspect.
- MailKit 5.0.0 telemetry: https://github.com/jstedfast/MailKit/blob/master/Telemetry.md

## 2026-11-21: Collector sanitizes the body

**Decision.**
- `BodySanitizer.Sanitize(textBody, htmlBody)` turns the body into capped plain text in the collector, so every consumer reads the same safe text.
- When a mail has an HTML part, it is used and the text part is ignored. The HTML part is what a mail client displays, and the two parts can differ.
- HTML is parsed with AngleSharp 1.10.5 (MIT, no dependencies), checked with dotnet-inspect. An HTML5-compliant parser builds the same element tree as a mail client, which deciding what is hidden needs. The parser caps nesting at 512.
- Dropped: `head`, `title`, `script`, `style`, `template`, embedded and media elements (`iframe`, `object`, `svg`, `img` and similar), `select`, comments, and elements hidden by the `hidden` attribute or by an inline style (`display:none`, `visibility:hidden`, `mso-hide:all`, opacity below 0.1, font size 0 or below 3px/3pt, zero height or width with `overflow:hidden`, text-indent or offsets of -500 or less). An inline style containing a backslash (a CSS escape) counts as hidden. Only the `hidden` and `style` attributes are read, so link targets and image sources are never extracted.
- Text processing, in order: line breaks kept, other whitespace turned into spaces; Unicode Cf, Cc, Co and Cs stripped per line (lone surrogates become U+FFFD); NFKC normalization; URLs (`scheme://`, `www.`, `mailto:`, and host names followed by a path) replaced with `[link]`; spaces collapsed, lines trimmed, at most one empty line in a row; result capped at 20,000 characters. Input is cut to 1,000,000 characters first.
- Stripping runs before URL matching so a zero-width character cannot split a URL, and NFKC folds fullwidth look-alikes before URL matching.
- The regexes use `RegexOptions.NonBacktracking`, so matching is linear in the input length.
- `<` and `>` are not neutralized here. That depends on the prompt format and belongs to the summarizer.
- `BodySanitizer.Version` (now 1) changes whenever the output for the same input changes, and is recorded on the collected event. A re-sanitize is a re-collect from IMAP.

**Known gaps.** Hiding is detected from inline styles only. Not detected: classes hidden by a `<style>` sheet, text coloured like its background, `clip`, `transform` and similar.

**Verified.** Unit tests in `tests/Mothership.Collector.Tests/Sanitization/BodySanitizerTests.cs` (hostile markup, hidden-element styles, unclosed markup, URL forms including zero-width and fullwidth, unsafe characters, layout, caps, deep nesting). **Not verified:** real mail from Proton Bridge, large real-world newsletters, and whether 20,000 characters suits the summarizer's context window.

## 2026-11-21: Mail id includes an account label; sender is an address only; skipped mails are events

**Mail id.** `<accountId>-<uidValidity>-<uid>`, for example `proton-1795293074-42`. `Imap__AccountId` is a required label of 1 to 32 lowercase ASCII letters and digits, checked at startup. It is also the checkpoint key and is carried on every event as `accountId`.
- A label rather than the IMAP username keeps the address out of ids, which may appear in URLs and logs.
- The `Message-ID` header was rejected: it is set by the sender, so it can be forged or collide.
- Consequence: after a UIDVALIDITY change (a Bridge re-sync, every GreenMail restart), mails are collected again under new ids. Changing `Imap__AccountId` has the same effect.

**Sender and subject.**
- `from` is the address of the first From mailbox only, from MimeKit's `MailboxAddress.GetAddress(idnEncode: true)` (MimeKit.Core 5.0.0, checked with dotnet-inspect). The display name is dropped, so it cannot pose as another address. International domains become punycode, so look-alike characters are visible. If there is no mailbox or encoding fails, `from` is null.
- Address and subject pass through `TextSanitizer` (Unicode Cf, Cc, Co and Cs removed; capped at 254 and 500 characters). Both stay untrusted.
- `to` is not carried. In a personal inbox it is almost always the owner.

**`MailSkipped`.** A mail that is not downloaded is recorded as `MailSkipped` (`<mailId>.skipped`) with `reason` (`TooLarge` or `SizeUnknown`), `sizeBytes`, `maxBytes`, and subject, sender and date from the IMAP envelope. The checkpoint moves past it like any other mail.
- On the wire the reason is the enum member name as a string, so other languages match on the name.
- Adding a reason is not additive: `System.Text.Json` throws on an unknown enum name. A new reason needs a schema version bump, and consumers must handle it before the collector emits it.

**Verified.** Unit tests for the mail id, both events' serialization, sender extraction and the account id rule. In the AppHost with a 1000-byte limit, two fixtures were recorded as `MailSkipped`, the other four as `MailCollected`. **Not verified:** a server that reports no size, the real Proton Bridge.

## 2026-11-21: Collector publishes MailCollected and keeps a checkpoint

(Since "Collector can skip mails before a date", the searches below can also be limited by date.)

**Decision.**
- `MailCollected` and `MailSkipped` live in `Mothership.Contracts` with the topic and header names. Record key is the mail id, headers `event-type` and `event-id` (`<mailId>.collected`). Correlation id is the mail id; causation id is the event's own id.
- One idempotent `Confluent.Kafka` producer per app, shared by the event publisher and the checkpoint store. A send the broker does not acknowledge throws and stops the poll.
- The checkpoint `{ uidValidity, lastUid }` is written to the compacted `mail.collector-state` topic, keyed by `Imap__AccountId`, after each mail's event. The collector reads the topic to the end on startup.
- With a checkpoint whose UIDVALIDITY matches, the collector fetches every mail with a higher UID, read or not. Without one, or after a UIDVALIDITY change, it fetches the unread mails.
- A UID search `n:*` always matches the highest UID, even when it is below `n` (RFC 9051, 6.4.9), so results are filtered to UIDs above the checkpoint.
- Topics are created by `dev/kafka-init/create-topics.sh` in the `apache/kafka:4.2.2` image. It creates each missing topic and sets its configuration on every run. The AppHost runs it as `kafka-init`, and every Kafka app waits for it. Compose runs a copy (see "Compose runs published images").

**Why at-least-once, not transactions.** One Kafka transaction for event and checkpoint would remove the duplicate after a crash between the two, but every consumer would then need `isolation.level=read_committed`. Consumers are already idempotent by mail id, so a rare duplicate is cheaper.

**Known gaps.**
- A mail read in another client before the first checkpoint exists is never collected.
- After a UIDVALIDITY change, unread mails are collected again under new ids. In dev, every AppHost restart re-collects the fixtures.

**Verified.** In the AppHost on macOS: `kafka-init` created the topics with the expected configuration; the collector appended 6 events and 6 checkpoints, then nothing on later polls or after a restart. **Not verified:** a new mail arriving while running, a UIDVALIDITY change while running, the real Proton Bridge, Compose.

**Sources.**
- Confluent.Kafka 2.16.0, checked with dotnet-inspect: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html
- UID range semantics: https://www.rfc-editor.org/rfc/rfc9051#section-6.4.9
- Aspire `WaitForCompletion`, `WithEntrypoint`, `KafkaServerResource.InternalEndpoint` (13.6.5), checked with dotnet-inspect.

## 2026-11-16: Collector checks message size before downloading

**Decision.**
- Before downloading, the collector asks the server for each message's size (`FETCH RFC822.SIZE`).
- Messages larger than `Imap__MaxMessageBytes` (default 25 MiB) are not downloaded and are recorded as `MailSkipped`. A message whose size the server does not report is treated the same way.
- This limit protects the collector's memory. It is separate from the sanitizer's cap on the body text.

**Known gap.** The limit trusts the size the server reports. The download itself is not capped.

**Not verified.** The real Proton Bridge.

## 2026-11-16: Attachment metadata is carried in the event

**Decision.**
- The collector lists each mail's attachments as metadata only (file name, declared content type, decoded size) in `attachments: { count, items[] }`. Attachment content is never stored or passed on.
- An attachment is a part with `Content-Disposition: attachment` (MimeKit's `MimeMessage.Attachments`). Inline parts such as logos are not counted, nor is a file sent without that header.
- At most 20 items are listed; `count` is always the full number.
- File names pass through `TextSanitizer` (capped at 100 characters); an empty result becomes null. They stay untrusted.
- A content type that is not `type/subtype` in RFC 6838 restricted-name characters becomes `unknown`.
- Size is the decoded size, measured with MimeKit's `MeasuringStream`. Null for an attached message.

**Why a structured field.** The overview can show attachments without the LLM, and the summarizer can add them to the prompt as context. When it does, the prompt version is bumped.

**Verified.** Unit tests in `tests/Mothership.Collector.Tests`. **Not verified:** real mail from Proton Bridge, attachments without a Content-Disposition header.

## 2026-11-15: Mail data in the log is kept forever and protected as a whole

**Decision.** `mail.events` keeps subject, sender, dates, the sanitized body and the LLM summary permanently. Fields are not encrypted and nothing is deleted per mail. The whole log is treated as sensitive and protected at the storage level.

**Why.**
- LLM output is not reproducible, so the log must hold it for replay to rebuild what was shown.
- This is a single-user, local system. Proton Bridge already keeps decrypted mail on the same machine, so the log is a second copy, not a new kind of exposure.

**Protection.**
- Network: Kafka is never exposed beyond the host or Compose network. No published broker port in Compose.
- Disk: full-disk encryption on the host is recommended (FileVault, LUKS) but not required. It is not enabled on the current dev machine.
- Logs: no bodies, no credentials. Subjects and senders may appear. Logs stay local.

**No backups.** Proton is the source of truth. Losing the Kafka volume loses only derived data: re-collecting and re-summarizing rebuilds it, with new summaries.

**Not covered, accepted.**
- A lost machine without disk encryption exposes the log and Bridge's data alike.
- Forgetting a specific mail. A mail deleted in Proton stays in the log.
- Software running as the owner can read the log, as it can read Bridge.
- Nothing may be added to the log "temporarily" on the assumption that it can be removed later.

**Revisit if.** The owner wants per-mail or time-based forgetting, the log leaves this machine, or more than one person uses the system. The preferred next step is crypto-shredding: encrypt the mail fields with a per-mail key kept outside Kafka, so deleting the key erases the mail from every replay.

## 2026-11-15: Apache Kafka as the event log

**Decision.** The event log is Apache Kafka 4.2 (KRaft, single node).

**Why.** The owner wants to learn the log most of the industry uses. NATS JetStream (used first) fits the requirements more directly, so this trades convenience for learning value. Kafka and its clients are FOSS (Apache 2.0 or BSD).

**Rejected.** NATS JetStream (see above). KurrentDB (source-available, not FOSS). Redpanda (BSL). Marten (couples every reader to its Postgres schema).

**What Kafka lacks compared with JetStream, and how we cover it.**
- *Server-side filtering by subject.* All mail events go to one topic; consumers skip types they do not handle.
- *Bounded redelivery.* Consumer groups track an offset, not per-message acks. Each consumer retries in-process a bounded number of times, then writes the event to the dead-letter topic, logs it and commits past it. Known gap: an event that crashes the process restarts the counter. Share groups (KIP-932) give up ordering, so we do not use them.
- *Content-keyed dedup.* The idempotent producer only removes retries within one session, so consumers are idempotent by mail id.
- *Footprint.* A JVM broker (~240 MB image, several hundred MB RAM).

**Log layout.**
- `mail.events`: every mail event type, one partition, `retention.ms=-1` and `retention.bytes=-1`. Record key is the mail id.
- One topic, not one per mail. Per-entity streams pay off when you load one entity's history to make a decision. Here each event type has a single writer and consumers read the whole log.
- `mail.collector-state`: compacted, keyed by account. Only the latest checkpoint per account is kept.
- `mail.events.dead-letter`: poison events, with the source offset and error in headers. Permanent retention.
- Topic names use dots and hyphens, never underscores (`.` and `_` collide in Kafka metric names).
- Compose and tests run with `auto.create.topics.enable=false`; topics come from the init step.

**Record format.** Value is the JSON event. Headers `event-type` (to skip without parsing) and `event-id` (deterministic, such as `<mailId>.collected`). Producers enable idempotence explicitly.

**Consumers.**
- Each consumer app is a consumer group named after the app. An offset is committed only after its event is handled.
- `Web` uses no consumer group. It reads `mail.events` from the earliest offset on every start.
- Rebuilding another app: `kafka-consumer-groups.sh --reset-offsets --to-earliest --group <app> --topic mail.events --execute`, with the app stopped.

**Clients.** .NET: `Confluent.Kafka` 2.16.0. Go: `github.com/twmb/franz-go` v1.22.4 and `github.com/twmb/franz-go/pkg/kadm` v1.20.1 (pure Go, no cgo).

**Configuration.** Apps read `ConnectionStrings__kafka` (bootstrap servers). Aspire injects it in dev; Compose sets it by hand.

**Revisit if.** More than one partition is needed. Adding partitions changes which partition a key maps to, so create a new topic and migrate instead of `--alter`.

**Sources.**
- Kafka releases: https://kafka.apache.org/community/downloads/
- Official image: https://hub.docker.com/r/apache/kafka
- Kafka 4.0 and KIP-932: https://blog.2minutestreaming.com/p/apache-kafka-4-0-release
- franz-go: https://github.com/twmb/franz-go

## 2026-11-15: Dev-only exception to FOSS: Aspire's AddKafka

**Decision.** The dev AppHost uses Aspire's `AddKafka` with `WithKafkaUI()`. Its image, `confluentinc/confluent-local:8.2.0`, bundles Confluent REST Proxy under the Confluent Community License, which is not FOSS. This is the only exception, and it is dev-only: Compose and tests run `apache/kafka:4.2.2`.

**Why.** Three calls replace about 20 lines of KRaft settings and add a Kafka UI. The license only restricts offering the software as a competing service.

**Conditions.**
- Dev and deploy run the same Kafka version (`confluent-local:8.2.0` is Kafka 4.2). When Aspire bumps its image, bump Compose with it.
- No app references an Aspire package. Apps use plain `Confluent.Kafka` (or `franz-go`) and read `ConnectionStrings__kafka`.
- Tests and Compose are the reference for broker behaviour.
- Topic auto-creation stays on in dev: Aspire's health check produces to `healthchecks-topic`, and with auto-create off the broker never reports healthy. Apps must still never rely on it.
- Kafka UI: `kafbat/kafka-ui:v1.5.0` (Apache-2.0), dev only.

**Revisit if.** Aspire's health check can be replaced, or it switches to a FOSS image. Then turn auto-create off in dev too.

**Sources.**
- Aspire Kafka hosting: https://aspire.dev/integrations/messaging/apache-kafka/apache-kafka-host/
- Injected variables: https://aspire.dev/integrations/messaging/apache-kafka/apache-kafka-connect/
- Health check: https://github.com/dotnet/aspire/blob/main/src/Aspire.Hosting.Kafka/KafkaBuilderExtensions.cs
- `confluent-local` licences: https://docs.confluent.io/platform/current/installation/docker/image-reference.html
- kafbat/kafka-ui: https://github.com/kafbat/kafka-ui

## 2026-11-15: No Alpine; read-only frontend

**Decision.**
- The frontend uses htmx plus native HTML and CSS (`<details>`, `popover`, `:has()`). No Alpine.
- If client-side state is ever genuinely needed, add Alpine's CSP build (`@alpinejs/csp`), never the standard build.
- The frontend serves GET endpoints only, and no request changes state.

**Why.**
- The page is a read-only digest: expand, filter, refresh. Native HTML, CSS and htmx cover that.
- Standard Alpine evaluates attribute text with `new Function`, which needs `'unsafe-eval'` in the CSP. The CSP build parses a limited syntax itself.
- With GET only, injected `hx-*` attributes can only re-read what is already visible.

**Revisit if.** Re-summarizing should be triggered from the page. That is the first state-changing request: it needs CSRF protection and should publish a request event rather than call the summarizer.

**Sources.**
- Alpine CSP build: https://alpinejs.dev/advanced/csp

## 2026-11-15: IMAP TLS is pinned; plain IMAP only in Development

**Decision.**
- `Imap__UseTls` defaults to `true`. The collector then uses STARTTLS and accepts the server certificate only if its SHA-256 fingerprint equals `Imap__CertificateFingerprint`.
- `Imap__UseTls=false` (for GreenMail) is rejected at startup in every environment except `Development`, so an unset or misspelled environment fails closed.
- There is no "accept any certificate" option.

**Why.** Bridge uses a self-signed certificate, so chain validation cannot work. Pinning is the narrow replacement.

**Not verified.** The real Proton Bridge: its STARTTLS default and how best to obtain its fingerprint.

## 2026-11-14: Polyglot apps, Go frontend, .NET 11

**Decision.**
- Apps may use different languages. Each choice is recorded here.
- `Web` is Go with templ and htmx. The owner wants to explore this stack.
- C# projects target .NET 11. An LTS release is not required.

**Consequences.**
- The JSON wire format is the event contract. `Mothership.Contracts` is only the C# binding. The Go app defines its own types, and both languages' tests read the same sample events.
- JavaScript is limited to vendored htmx, a CSP with `script-src 'self'` and no `'unsafe-eval'`, htmx eval and script tags disabled, and email-derived data never in attributes a script evaluates.

**Sources.**
- htmx security: https://htmx.org/docs/#security
