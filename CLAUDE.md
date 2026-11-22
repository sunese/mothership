# Mothership

A personal, local, event-driven system. It reads a Proton Mail inbox read-only, summarizes each mail with a local LLM, and serves an HTML overview page. It is built as small independent apps (mostly C#, with a Go frontend) around an Apache Kafka event log, so any app's state can be rebuilt by replaying events.

The owner builds this partly to learn, so prefer the clear, idiomatic version of a pattern over a shortcut. Some over-engineering is intentional.

Phase 1 is mail only. Do not build calendar or other sources yet, but do not make them hard to add.

## Design principles

Mothership should feel like a capable personal assistant, yet be safe because of how it is built, not because of how well it behaves. When a choice is unclear, these decide it.

- **Observe, summarize, inform.** The system gives the owner a clear picture. The owner decides and acts.
- **Code holds authority. The model is a function.** The LLM turns one piece of text into a few validated fields. It has no tools, no memory and no way to trigger anything. Nothing it outputs is executed or followed.
- **Untrusted input stays data.** Email content never becomes instructions, code, links or markup anywhere in the pipeline.
- **Capabilities are granted, never assumed.** Each app gets the narrowest access its job needs: its own credentials, its own subjects, read-only where possible. A new capability is a new, separately reviewed app or event, never a quiet widening of an existing one.
- **Acting is separate and confirmed.** If the system ever acts in the world, each action needs explicit human confirmation, is recorded as an event and lives in its own app. Phase 1 has no actions.
- **Everything is auditable and replayable.** Every decision leaves an event. State can be rebuilt from the log. LLM output is stored, never regenerated on replay.
- **Fail closed.** When something is wrong (certificate, config, model output), stop or record a failure. Never guess.
- **Small surface beats clever defenses.** Prefer removing a capability over guarding it. Every dependency, script, endpoint and permission must justify itself.

## Before you write code

- Verify every library, package, API and CLI against current official docs before using it. Do not rely on remembered names or signatures. Note the doc URL in a comment or in `docs/decisions.md`.
- If the docs contradict this file or `docs/architecture.md`, stop and say so. Do not guess.
- Record non-obvious choices in `docs/decisions.md`.
- Work in phases and stop for review after each. Do not build later phases early.
- Say plainly what you did not verify (real Proton Bridge, larger models, real hardware). Never imply it works if it was only tested against fakes.

## Architecture in one screen

- Apache Kafka (4.2, KRaft, single node, the official `apache/kafka` image in Compose and tests) is the central append-only log (FOSS, Apache 2.0). Apps read the bootstrap servers from `ConnectionStrings__kafka`. It stores events only. Apps are separate processes that connect to it as clients and share nothing but topic names, header names and event contracts, so an app in any language can join. It was chosen over NATS JetStream for learning value; see `docs/decisions.md` for what that costs.
- Apps:
  - `MailCollector` (publisher): read-only IMAP via Proton Bridge, sanitizes, writes bodies to the blob store, appends events.
  - `Summarizer` (consumer and publisher): one tool-free LLM call per mail, appends `MailSummarized` or `SummarizationFailed`.
  - `DigestProjector` (consumer, Go): builds the read model in memory and serves the overview page with templ and htmx. It is strictly read-only: GET endpoints only, and none of them changes anything.
  - `BlobSweeper`: deletes blobs older than the retention period (30 days). The only app that may delete blobs. No Kafka access.
  - `Notifier` (optional, last phase, consumer): push notifications.
- Log layout:
  - One topic, `mail.events`, holds every mail event type. One partition, `retention.ms=-1` and `retention.bytes=-1`. It is the permanent log, not a work queue. There is no topic per mail.
  - Record key is the mail id. Value is the JSON event. Header `event-type` names the event; header `event-id` is a deterministic id (for example `<mailId>.collected`). Consumers skip event types they do not handle.
  - Collector polling state lives in the compacted topic `mail.collector-state`, keyed by account. The collector reads it to the end on startup to get its last state.
  - Poison events go to `mail.events.dead-letter`.
  - Topics are created by an explicit init step, and apps never create topics. Compose and tests run with `auto.create.topics.enable=false`; dev must leave it on for Aspire's health check, so never rely on it. Topic names use dots and hyphens, never underscores.
  - Each consumer app is one consumer group, named after the app, and commits an offset only after the event is handled. Kafka has no bounded redelivery, so each consumer retries in-process a bounded number of times, then dead-letters the event and commits past it. A rebuild resets the group's offsets to earliest with the app stopped.
  - `DigestProjector` uses no consumer group: it reads `mail.events` from the earliest offset on every start, so startup is the replay.
  - Producers enable idempotence. That only removes retries within one producer session, so consumers must be idempotent, keyed by mail id.
- Raw email bodies never go into events. They go into the blob store (content-addressed, retention-limited). Events carry a hash and a reference.
- LLM output is stored as events, so replay never calls the LLM. Re-summarizing is an explicit command that produces new events.
- No relational database in phase 1. The projector rebuilds its model by replay. A SQLite-backed read model may be added later behind the existing interface (read model and checkpoint in one transaction, file disposable).

## Repository layout

```
src/   Mothership.Contracts, Mothership.BlobStore, Mothership.BlobSweeper, Mothership.MailCollector,
       Mothership.Summarizer, Mothership.DigestProjector, Mothership.Notifier,
       Mothership.AppHost (dev only)
tests/ one test project per app, plus IntegrationTests and SmokeTests
dev/   fixtures (.eml, including hostile ones) and seed tooling
deploy/ hand-written compose.example.yaml, nginx.conf, per-app *.env.example
docs/  architecture.md, decisions.md, runbook.md
```

- The event contract is the JSON wire format, not any one language's types. `Contracts` is the C# binding of it and holds event types and serialization only. Keep behavior out of it. Apps in other languages define their own types, and each language's tests deserialize the same sample events.
- `BlobStore` is a library (interface plus filesystem implementation). It is not a service.
- Do not add shared projects casually. Shared code is how independent apps become coupled.

## Hard rules

- Polyglot is fine: pick the language that suits each app and record the choice in `docs/decisions.md`. C# projects target .NET 11 (an LTS release is not required). The frontend (`DigestProjector`) is Go with templ and htmx.
- Aspire is for local development orchestration only. Deployment is a separate, hand-written Docker Compose file. Do not use Aspire's publish or deploy features.
- No app references any Aspire hosting package, and every app must run, be configured and be deployed without the AppHost. The AppHost only injects configuration as environment variables, and anything it injects (connection strings, service-discovery entries, OTel endpoints) must be settable by hand in Compose.
- Nothing may send, delete, move or flag mail. The collector uses `EXAMINE` and `BODY.PEEK` only and contains no SMTP code.
- No secrets in the repo, in events, in logs, or as baked-in defaults. Never log email bodies or credentials.
- Events: past-tense names, small, versioned, additive-only changes, with occurred-at, recorded-at, correlation id and causation id. Consumers ignore unknown event types and unknown fields and tolerate duplicate delivery.
- Projections are pure and deterministic. Time comes from event metadata, never from `now()`. Anything time-dependent (such as staleness) is computed at render time outside the projection, through a clock abstraction.
- The LLM supplies only `summary`, `category`, `urgency` and `actionNeeded`. Sender, subject and dates always come from code.

## Security rules

- Email content is untrusted data. The summarizer makes one LLM call per mail with no tools, no history and no retrieval, using schema-constrained JSON output at temperature 0 and a capped `num_predict`. Validate the output in code. Retry at most twice, then append `SummarizationFailed` and move on.
- Sanitize bodies in the collector: HTML to text, drop script, style, head and hidden elements, replace URLs with `[link]`, strip Unicode categories Cf, Cc, Co and Cs, cap the size. Neutralize `<` and `>` before wrapping the body in the prompt.
- Everything rendered to HTML is escaped (templ escapes by default; never use its raw-HTML escape hatches on email-derived data). No remote resources and no links derived from email content.
- Email-derived data appears only as escaped text content, never inside `hx-*` or any other attribute that a script evaluates.
- The frontend serves GET endpoints only, and no request changes state. Injected htmx attributes can then only re-read what is already visible. Any future state-changing request (such as requesting a re-summarize) is a deliberate change recorded in `docs/decisions.md`, not a quiet addition.
- JavaScript only as vendored, self-hosted htmx. Prefer native HTML and CSS (`<details>`, `popover`, `:has()`) for interaction. If client-side state is ever genuinely needed, add Alpine's CSP build (`@alpinejs/csp`), never the standard build, and record why.
- No inline scripts. The Content-Security-Policy is strict, with `script-src 'self'` and no `'unsafe-eval'` or `'unsafe-inline'`. Set `htmx.config.allowEval` and `htmx.config.allowScriptTags` to `false`.
- Pin the Bridge certificate fingerprint from config and fail closed in Production if it is missing or wrong.
- Dangerous options (such as accepting any certificate) must be explicit flags that are off by default and rejected in Production.

## Configuration

- Layering: `appsettings.json` (safe defaults only), then `appsettings.Development.json` (dev defaults, no secrets), then user secrets in dev, then environment variables, which win.
- Typed options with `ValidateOnStart`. Missing or invalid required settings must fail startup clearly.
- The layering above is for .NET apps. Apps in other languages read the same environment variables and apply the same rules: safe defaults only, validate at startup, fail clearly.
- Env var names use the .NET double-underscore form in every app, for example `Imap__Host`.
- Real `.env` files are never committed. Commit `*.env.example` only. Give each app its own env file so an app only sees its own settings.

## Build and test

```
dotnet build
dotnet test
```

For the Go frontend, from `src/Mothership.DigestProjector`:

```
go tool templ generate
go build ./...
go test ./...
```

Integration tests need Docker (Testcontainers). For running one app on its own, start the dependencies with `docker compose -f docker-compose.dev-deps.yaml up`, then `dotnet run --project src/<App>`. For the full dev environment, run the AppHost. Update this section with the exact commands once they exist and are verified.

## Testing expectations

- Unit tests: sanitization, mail id derivation, event serialization and versioning (unknown fields), LLM output validation, projection determinism, HTML escaping.
- Integration tests: idempotent appends, subscription resume after restart, collector against GreenMail, summarizer against a stub Ollama endpoint, projection rebuild from scratch.
- Replay test: delete the read model, replay, and get identical output.
- Failure tests: LLM down, malformed LLM JSON, Bridge unreachable, certificate mismatch, UIDVALIDITY change, poison event.
- Security tests: prove the collector never issues `STORE`, `COPY`, `APPEND`, `EXPUNGE`, `DELETE` or any SMTP command. Render the hostile fixtures and assert no raw script, event-handler attributes, email-derived links, or email-derived content inside htmx attributes appear in the output. Assert the frontend rejects every method except GET (and HEAD).
- A poison event is retried a bounded number of times, then skipped, logged and recorded. It never loops forever.

## Dev environment

The AppHost runs Kafka through Aspire's `AddKafka` with a data volume and Kafka UI (a recorded dev-only FOSS exception: its `confluent-local` image is not FOSS, so it must never appear in Compose), GreenMail (seeded over SMTP with fixtures), Ollama with a very small model by default, and the apps. A mode switch points the summarizer at an external Ollama endpoint for quality evaluation, with a separate event-store volume per mode. Mailpit is not used because it has no IMAP.

## Style

- C#: nullable enabled and warnings as errors for new code.
- Go: `gofmt` formatted and `go vet` clean.
- Small files, small apps, explicit names. No clever abstractions without a stated reason in `docs/decisions.md`.
- Keep the prompt text for the LLM in one versioned file, and record `model` and `promptVersion` in every `MailSummarized` event.
- When writing comments and documentation: always be neutral, conside and precise. Do not add irrelevant intentions or context from my prompts or design decisions to comments and documentation. Example that should be avoided: "/// What the collector reports about one attachment. Extracted by code, never by the LLM." The "Extracted by code, never by the LLM" part should be left out, as it is irrelevant.

## Language

- Be short, precise and concise, unless asked to be verbose or elaborate.
