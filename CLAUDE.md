# Mothership

A personal, local, event-driven system. It reads the owner's sources read-only, summarizes each item with a local LLM, and serves an HTML overview page. The first source is a mail inbox read over IMAP; calendar, RSS feeds and others are planned (see `BACKLOG.md`). It is built as small independent apps (mostly C#, with a Go frontend) around an Apache Kafka event log, so any app's state can be rebuilt by replaying events.

Source data never leaves your local network. Mothership uses no cloud LLM and sends nothing to any service outside your local network, so it can process mail and other data containing personal data, health data or customer inquiries. Cloud LLM providers are not supported, not even as an option.

Mothership is an alternative to agent tools such as OpenClaw. LLMs are reached only through programmatic, type-safe interfaces: code calls the model with a defined input and validates a typed output. The model never drives the system.

This is a learning project, and the code is written by hand. Prefer clear, idiomatic patterns over shortcuts, and simple designs over clever ones.

Phase 1 is mail only. Do not build other sources yet, but do not make them hard to add: keep mail-specific names and logic in mail-specific apps, topics and events, and keep anything shared free of mail assumptions.

## Design principles

Mothership should feel like a capable personal assistant, yet be safe because of how it is built, not because of how well it behaves. When a choice is unclear, these decide it.

- **Local network only.** No app sends source data (mail, calendar entries, feed items and so on), or anything derived from it, outside the local network: not to an LLM, not as telemetry, not as a notification. An endpoint that is not on loopback or a private network address is rejected at startup. Reading a source from outside the local network needs its own entry in `docs/decisions.md`.
- **Simplicity first.** Choose the simplest design that does the job. Every part should be small enough for one person to write and fully understand. Complexity needs a stated reason in `docs/decisions.md`.
- **Observe, summarize, inform.** The system gives the owner a clear picture. The owner decides and acts.
- **Code holds authority. The model is a function.** The LLM turns one piece of text into a few validated fields. It has no tools, no memory and no way to trigger anything. Nothing it outputs is executed or followed.
- **Untrusted input stays data.** Source content (mail, feed items, calendar descriptions) never becomes instructions, code, links or markup anywhere in the pipeline.
- **Capabilities are granted, never assumed.** Each app gets the narrowest access its job needs: its own credentials, its own topics, read-only where possible. A new capability is a new, separately reviewed app or event, never a quiet widening of an existing one.
- **Acting is separate and confirmed.** If the system ever acts in the world, each action needs explicit human confirmation, is recorded as an event and lives in its own app. Phase 1 has no actions.
- **Everything is auditable and replayable.** Every decision leaves an event. State can be rebuilt from the log. LLM output is stored, never regenerated on replay.
- **Fail closed.** When something is wrong (certificate, config, model output), stop or record a failure. Never guess.
- **Small surface beats clever defenses.** Prefer removing a capability over guarding it. Every dependency, script, endpoint and permission must justify itself.

## Before you write code

- Verify every library, package, API and CLI against current official docs. Do not rely on remembered names or signatures. Note the doc URL in a comment or in `docs/decisions.md`.
- If the docs contradict this file, stop and say so. Do not guess.
- Record non-obvious choices in `docs/decisions.md`.
- Work in phases and stop for review after each. Do not build later phases early.
- Say plainly what you did not verify (a real IMAP server, larger models, real hardware). Never imply it works if it was only tested against fakes.

## Architecture in one screen

- Apache Kafka 4.2 (KRaft, single node, official `apache/kafka` image in Compose and tests) is the append-only log. Apps read the bootstrap servers from `ConnectionStrings__kafka`. Apps are separate processes and share nothing but topic names, header names and event contracts, so an app in any language can join.
- Apps:
  - `Collector` (publisher): read-only IMAP, sanitizes the body, appends events.
  - `Summarizer` (consumer and publisher): one tool-free LLM call per mail, appends `MailSummarized` or `SummarizationFailed`.
  - `Web` (consumer, Go): builds the read model in memory and serves the overview page with templ and htmx. GET endpoints only.
  - `Notifier` (optional, last phase, consumer): notifications delivered within the local network only.
- Each source has its own collector app, credentials, topics (`<source>.events`, `<source>.collector-state`, `<source>.events.dead-letter`) and event types. Mail is the only source so far, so everything below describes mail.
- Topics (details in `docs/decisions.md`):
  - `mail.events`: every mail event type, one partition, permanent retention. Record key is the mail id, value is the JSON event, headers `event-type` and `event-id` (deterministic, for example `<mailId>.collected`).
  - `mail.collector-state`: compacted, the collector's checkpoint per account.
  - `mail.events.dead-letter`: poison events.
  - Topics are created by an explicit init step. Apps never create topics. Names use dots and hyphens, never underscores.
- Each consumer app is one consumer group named after the app and commits an offset only after handling the event. It retries a bounded number of times, then dead-letters the event and commits past it. `Web` uses no group and replays `mail.events` from the start on every start.
- Producers enable idempotence. Consumers are idempotent by mail id.
- `MailCollected` carries the sanitized body as text. Raw MIME and attachment content are never stored.
- LLM output is stored as events, so replay never calls the LLM. Re-summarizing is an explicit command that produces new events.
- No database in phase 1. `Web` rebuilds its model by replay.

## Repository layout

```
src/    Mothership.Contracts, Mothership.Collector, Mothership.Summarizer, Mothership.Web,
        Mothership.Notifier, Mothership.AppHost (dev only)
tests/  one test project per app, plus Contracts.Tests, IntegrationTests and SmokeTests
contracts/samples/  one JSON sample per event type and version, read by every language's tests
dev/    fixtures (.eml, including hostile ones) and seed tooling
deploy/ hand-written Compose file, kafka-init, .env.example, systemd units
docs/   decisions.md
```

- The event contract is the JSON wire format. `Contracts` is its C# binding and holds event types and serialization only. Apps in other languages define their own types, and each language's tests deserialize the same sample events.
- Do not add shared projects casually. Shared code is how independent apps become coupled.

### Inside a C# project

Group files by concern in folders. The namespace matches the folder (`Imap/ImapService.cs` is in `Mothership.Collector.Imap`). The project root holds only `Program.cs`, the hosted service and the handler it drives.

| Folder | Holds |
| --- | --- |
| `Configuration/` | options classes and their validators |
| `Events/` | building and publishing events (`IEventPublisher`, `EventPublisher`, event factories) |
| `Telemetry/` | the app's `ActivitySource`, `Meter` and telemetry helpers |
| `Network/` | local-network checks |
| `Prompts/` | versioned prompt files, embedded as resources |
| one folder per external system or domain step | for example `Imap/`, `Checkpoints/`, `Sanitization/`, `Ollama/`, `Summarization/` |

```
src/Mothership.Collector/      Program.cs, CollectorBackgroundService.cs
  Checkpoints/  Configuration/  Events/  Imap/  Sanitization/  Telemetry/
src/Mothership.Summarizer/     Program.cs, SummarizerBackgroundService.cs, MailEventHandler.cs
  Configuration/  Events/  Network/  Ollama/  Prompts/  Summarization/  Telemetry/
src/Mothership.Contracts/      Topics.cs, EventHeaders.cs, EventJson.cs
  Events/       event records and their enums
```

- Add a folder when a concern has two or more files, or one file that clearly belongs to a named concern. Do not nest deeper than one level.
- Interfaces live next to their implementation, not in a separate `Interfaces/` folder.
- Test projects mirror the source folders (`tests/Mothership.Collector.Tests/Imap/ImapServiceTests.cs`, namespace `Mothership.Collector.Tests.Imap`). Shared test helpers stay at the test project root.
- Go (`Web`) uses one package per directory as usual: `events/`, `feed/`, `inbox/`, `views/`.

## Hard rules

- Polyglot is fine: record each app's language in `docs/decisions.md`. C# targets .NET 11. `Web` is Go with templ and htmx.
- Aspire is for local development only. Deployment is a hand-written Docker Compose file. Do not use Aspire's publish or deploy features.
- No app references an Aspire package. Every app runs and is configured without the AppHost; anything the AppHost injects must be settable by hand in Compose.
- Collectors are read-only against their source. Nothing may send, delete, move or flag mail. The mail collector uses `EXAMINE` and `BODY.PEEK` only and contains no SMTP code.
- No secrets in the repo, in events, in logs, or as baked-in defaults. Never log email bodies, other source content or credentials. One exception: `Telemetry__CaptureModelContent` puts prompts, mail text and model answers on the summarizer's model spans; it is refused outside Development and set only by the AppHost, for fixture mail.
- Events: past-tense names, small, versioned, additive-only changes, with occurred-at, recorded-at, correlation id and causation id. Consumers ignore unknown event types and fields and tolerate duplicates.
- Projections are pure and deterministic. Time comes from event metadata, never from `now()`. Time-dependent values are computed at render time through a clock abstraction.
- For mail, a typed decision model supplies `category`, `urgency`, `actionNeeded`, `phishing` and `aiInstructions`, choosing only from options in the request; code applies the thresholds. The LLM supplies only `summary`. Sender, subject and dates always come from code.

## Security rules

- The summarizer is C# and calls Ollama only, at a configured endpoint on the local network (`Llm__Endpoint`, `Llm__Model`). It refuses an endpoint that does not resolve to a loopback or private network address. There is no cloud provider and no fallback to another endpoint.
- The summarizer makes one decision-model call (`/v1/systemone`) and one LLM call per mail, with no tools, no history and no retrieval. The LLM call uses schema-constrained JSON at temperature 0, `think: false` and a capped `num_predict`. Validate both outputs in code. Retry at most twice, then append `SummarizationFailed`.
- A mail the decision model flags as phishing or as containing instructions for an AI shows a warning, and its summary is hidden behind the original text.
- The OTLP exporter endpoint follows the same local-network rule.
- Every collector sanitizes source text before appending it. The mail collector sanitizes bodies: HTML to text, drop script, style, head and hidden elements, replace URLs with `[link]`, strip Unicode Cf, Cc, Co and Cs, cap the size. The summarizer neutralizes `<` and `>` before wrapping the body in the prompt.
- Everything rendered to HTML is escaped. Never use templ's raw-HTML escape hatches on source-derived data. No remote resources and no links derived from source content.
- Source-derived data appears only as escaped text content, never inside `hx-*` or any other attribute a script evaluates.
- The frontend serves GET (and HEAD) only, and no request changes state. A state-changing request is a deliberate change recorded in `docs/decisions.md`.
- JavaScript only as vendored htmx. Prefer native HTML and CSS for interaction. If client-side state is ever needed, use Alpine's CSP build (`@alpinejs/csp`), never the standard build.
- Strict CSP: `script-src 'self'`, no `'unsafe-eval'` or `'unsafe-inline'`, no inline scripts. `htmx.config.allowEval` and `htmx.config.allowScriptTags` are `false`.
- Pin the IMAP server's certificate fingerprint and fail closed if it is missing or wrong. Dangerous options are explicit, off by default and rejected outside Development.

## Configuration

- .NET layering: `appsettings.json` (safe defaults only), `appsettings.Development.json` (no secrets), user secrets in dev, environment variables, then secret files in `/run/secrets` (key-per-file, optional), which win. Only collectors, the apps with credentials, read secret files.
- In Compose, credentials reach the container as Compose secrets in `/run/secrets`, never as environment variables. The secrets are sourced from variables in `deploy/.env`, and each is targeted at its key in the double-underscore form (`Imap__Password`), owned by the container's user and mode `0400`.
- Typed options with `ValidateOnStart`. Missing or invalid settings fail startup clearly. Apps in other languages read the same environment variables and follow the same rules.
- Env var names use the .NET double-underscore form in every app, for example `Imap__Host`.
- Deployment settings are in one `deploy/.env`, copied from the committed `deploy/.env.example`. Compose uses it for interpolation only; each service lists its own variables under `environment`, so each app sees only its own settings. `.env` needs only what has no safe default.

## Build and test

```
dotnet build
dotnet test
```

For the Go frontend, from `src/Mothership.Web`:

```
go tool templ generate
go build ./...
go test ./...
```

Integration tests need Docker (Testcontainers) and run as part of `dotnet test`. To run only them:

```
dotnet test tests/Mothership.IntegrationTests
```

For the full dev environment, run the AppHost.

## Testing expectations

- Unit tests: sanitization, mail id derivation, event serialization and versioning (unknown fields), LLM output validation, projection determinism, HTML escaping.
- Integration tests: idempotent appends, resume after restart, collector against GreenMail, summarizer against a stub Ollama endpoint, projection rebuild from scratch.
- Replay test: delete the read model, replay, and get identical output.
- Failure tests: LLM down, malformed LLM JSON, IMAP server unreachable, certificate mismatch, UIDVALIDITY change, poison event.
- Security tests: the collector never issues `STORE`, `COPY`, `APPEND`, `EXPUNGE`, `DELETE` or any SMTP command. Rendering the hostile fixtures yields no raw script, event-handler attributes, email-derived links, or email-derived content in htmx attributes. The frontend rejects every method except GET and HEAD.
- A poison event is retried a bounded number of times, then dead-lettered. It never loops forever.

## Dev environment

The AppHost runs Kafka through Aspire's `AddKafka` without a data volume (every start begins with an empty log) and with Kafka UI (dev-only FOSS exception; its image must never appear in Compose), GreenMail seeded with fixtures, and the apps. Ollama is not started by the AppHost: it runs natively on the developer's machine (Docker on macOS has no GPU access), and the AppHost points the summarizer at `http://localhost:11434` with `qwen3.5:9b` and the decision model `pplx-decider-flash` (Ollama 0.40 or later). Pointing it at another Ollama machine on the local network is a change to `Llm__Endpoint`.

## Style

- C#: nullable enabled and warnings as errors.
- Go: `gofmt` formatted and `go vet` clean.
- Small files, small apps, explicit names. No clever abstractions without a stated reason in `docs/decisions.md`.
- Keep the LLM prompt and the decision questions in versioned files, and record `model`, `decisionModel` and `promptVersion` in every `MailSummarized` event.
- Comments and documentation are neutral, concise and precise. Leave out intentions or design context that does not help the reader. Avoid, for example: "/// What the collector reports about one attachment. Extracted by code, never by the LLM." The second sentence is irrelevant there.

## Git

- Never stage changes in Git unless explicitly told to.

## Language

- Be short, precise and concise, unless asked to be verbose or elaborate.
