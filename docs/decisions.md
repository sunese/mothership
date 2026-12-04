# Decisions

## TBD

Open decisions. Each one moves into a dated entry below once it is made.

- **Blob store user and volume permissions.** Files are `0600` and directories `0700`, so the collector and summarizer must run as the same uid, and a pre-existing root directory such as a Docker volume keeps its own mode. Decide the uid for both apps in Compose and how the volume's root is created and permissioned.
- **Accepting the sweep/write race.** If the sweeper deletes a blob while a writer is refreshing it, the writer can return an id whose blob is gone, and the summarizer records a failure. Currently accepted as rare. Confirm, or close it (for example, a grace period, or the writer re-checking that the blob exists after refreshing it).

## 2026-11-22: OpenTelemetry per app, exported over OTLP only when configured

**Decision.**
- Each .NET app configures OpenTelemetry in its own `Program.cs`: logs through the logging provider, traces from its own `ActivitySource`, metrics from its own `Meter` plus runtime metrics. The OTLP exporter is added only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; all other settings come from the standard `OTEL_*` environment variables (`OTEL_SERVICE_NAME`, `OTEL_EXPORTER_OTLP_PROTOCOL`, …). The AppHost injects these; in Compose they are set by hand.
- The template `Mothership.ServiceDefaults` project is not used. It targets ASP.NET Core and would be a shared project between independent apps.
- Source and meter names are the app's assembly name (`Mothership.Collector`, `Mothership.BlobSweeper`).
- Collector spans: `load checkpoint`, `poll inbox` per poll, `collect mail` per mail (attribute `mothership.mail.id`), and a producer span `send {topic}` per Kafka record with the Kafka messaging attributes from the semantic conventions. Metric `mothership.collector.events.published`, tagged with `mothership.event.type`.
- Blob sweeper: span `sweep blobs` per sweep; metrics `mothership.blob_sweeper.blobs.deleted` and `mothership.blob_sweeper.sweeps.failed`.
- MailKit's IMAP metrics (meter `mailkit.net.imap`) are exported. Its attributes are server address, port, scheme, operation and error type. MailKit's spans are not exported, because their attributes are not documented.
- Records on `mail.events` carry W3C trace context headers (`traceparent`, optionally `tracestate`) written by `DistributedContextPropagator.Current`, when a span is recorded. The headers are optional telemetry, not part of the event contract. Because the log is replayed, consumers should add the producer's context as a span link, not use it as the parent.
- Not covered: Confluent.Kafka has no OpenTelemetry instrumentation. The Summarizer, Notifier and DigestProjector have no telemetry yet; the Go frontend needs the OpenTelemetry Go SDK and `.WithOtlpExporter()` on its AppHost resource.
- Telemetry carries ids, event types, topics and counts. No subject, sender or body.

**Verified.** In the AppHost on macOS: structured logs, the collector's spans and the sweeper's span appear in the dashboard with the attributes above, after a GreenMail restart re-collected 6 mails. **Not verified:** metrics in the dashboard (the Aspire CLI does not list metrics), Compose, an OTLP collector other than the Aspire dashboard.

**Sources.**
- OpenTelemetry .NET 1.21.0 (`OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Instrumentation.Runtime`), `UseOtlpExporter`, `AddRuntimeInstrumentation`, checked with dotnet-inspect: https://opentelemetry.io/docs/languages/dotnet/exporters/
- Kafka messaging semantic conventions: https://opentelemetry.io/docs/specs/semconv/messaging/kafka/
- `System.Diagnostics.DistributedContextPropagator`, `Activity.AddException` (.NET 11), checked with dotnet-inspect.
- MailKit 5.0.0 `Telemetry.ImapClient.Configure` and `MeterName`, checked with dotnet-inspect; attributes: https://github.com/jstedfast/MailKit/blob/master/Telemetry.md

## 2026-11-21: Mail id includes an account label; sender is an address only; skipped mails are events

**Mail id.** `<accountId>-<uidValidity>-<uid>`, for example `proton-1795293074-42`. `Imap__AccountId` is a required label of 1 to 32 lowercase ASCII letters and digits, checked at startup. It is also the checkpoint key and is carried on every event as `accountId`.
- A label rather than the IMAP username keeps the address out of ids, which may appear in URLs and logs.
- The id stays tied to UIDVALIDITY. The `Message-ID` header was rejected: it is set by the sender, so it can be forged or collide.
- Consequence: after a UIDVALIDITY change (a Proton Bridge re-sync, every GreenMail restart), mails are collected again under new ids. Changing `Imap__AccountId` has the same effect.

**Sender and subject.**
- `from` is the address of the first From mailbox only, from MimeKit's `MailboxAddress.GetAddress(idnEncode: true)` (MimeKit.Core 5.0.0, checked with dotnet-inspect). The display name is dropped, so it cannot pose as another address. International domains become punycode (`xn--…`), so look-alike characters are visible. If there is no mailbox or encoding fails, `from` is null.
- Address and subject pass through `TextSanitizer` (Unicode Cf, Cc, Co and Cs removed; capped at 254 and 500 characters). Both stay untrusted: the From header can be forged and a quoted local part may contain any printable character.
- `to` is no longer carried. In a personal inbox it is almost always the owner.

**`MailSkipped`.** A mail that is not downloaded is recorded as `MailSkipped` (`<mailId>.skipped`) with `reason` (`TooLarge` or `SizeUnknown`), `sizeBytes`, `maxBytes`, and subject, sender and date from the IMAP envelope (`FETCH ENVELOPE`, no body download). The checkpoint moves past it like any other mail.
- In C# the reason is the enum `MailSkipReason`; on the wire it is the member name as a string, so the numeric order does not matter and other languages match on the name.
- Adding a reason is not an additive change: `System.Text.Json` throws on an unknown enum name, so an older C# consumer would dead-letter the event. A new reason needs a schema version bump, and consumers must handle it before the collector emits it.

**Events.** `MailCollected` and `MailSkipped` implement `IMailEvent` in `Mothership.Contracts`, whose static `EventType` gives the `event-type` header. Both are schema version 1; `MailCollected` changed shape before any consumer existed.

**Verified.** Unit tests for the mail id, both events' serialization, sender extraction (display name, look-alike display name, IDN, several mailboxes, none) and the account id rule. In the AppHost with a 1000-byte limit, two fixtures were recorded as `MailSkipped` with envelope subject and sender, the other four as `MailCollected`, and the checkpoint reached UID 6. **Not verified:** a server that reports no size, the real Proton Bridge.

## 2026-11-21: Collector publishes MailCollected and keeps a checkpoint

**Decision.**
- `MailCollected` (schema version 1) lives in `Mothership.Contracts` with the topic and header names. Record key is the mail id, headers `event-type` and `event-id` (`<mailId>.collected`). Correlation id is the mail id; causation id is the event's own id.
- One idempotent `Confluent.Kafka` producer per app, shared by the event publisher and the checkpoint store. A send that the broker does not acknowledge throws and stops the poll.
- The checkpoint `{ uidValidity, lastUid }` is written to the compacted `mail.collector-state` topic, keyed by `Imap__AccountId`, after each mail's event. The collector reads the topic to the end on startup.
- With a checkpoint whose UIDVALIDITY matches, the collector fetches every mail with a higher UID, read or not. Without one, or after a UIDVALIDITY change, it fetches the unread mails.
- A UID search `n:*` always matches the highest UID, even when it is below `n` (RFC 9051, 6.4.9), so results are filtered to UIDs above the checkpoint.
- Topics are created by `deploy/kafka-init/create-topics.sh` in the `apache/kafka:4.2.2` image. It creates each topic if missing and sets its configuration every run, so a topic auto-created earlier gets the right settings. The AppHost runs it as `kafka-init`; every Kafka app waits for it to complete. It connects through the broker's internal listener, the only one reachable from another container.

**Why at-least-once, not transactions.** Writing the event and the checkpoint in one Kafka transaction would remove the duplicate after a crash between the two, but every consumer would then need `isolation.level=read_committed` (the Java and franz-go defaults are `read_uncommitted`). Consumers are already idempotent by mail id, so a rare duplicate is cheaper.

**Known gaps.**
- A mail read in another client before the first checkpoint exists is never collected.
- After a UIDVALIDITY change, unread mails are collected again under new mail ids. GreenMail picks a new UIDVALIDITY on every restart, so in dev every AppHost restart re-collects the fixtures.
- ~~A mail over `Imap__MaxMessageBytes` is only logged.~~ Resolved 2026-11-21: it is recorded as `MailSkipped` (see the entry below).

**Verified.** In the AppHost on macOS: `kafka-init` created the topics with the expected configuration, including updating an auto-created `mail.events`; the collector appended 6 events and 6 checkpoints, then appended nothing on later polls or after a restart. Unit tests for the mail id, event serialization and UID filtering. **Not verified:** a new mail arriving while running, a UIDVALIDITY change while running, the real Proton Bridge, Compose.

**Sources.**
- Confluent.Kafka 2.16.0 API, checked with dotnet-inspect: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html
- MailKit 5.0.0 `SearchQuery.Uids`, `UniqueIdRange`, checked with dotnet-inspect.
- UID range semantics: https://www.rfc-editor.org/rfc/rfc9051#section-6.4.9
- Aspire `WaitForCompletion`, `WithEntrypoint`, `KafkaServerResource.InternalEndpoint` (13.6.5), checked with dotnet-inspect.

## 2026-11-15: Blob store is a content-addressed directory, one capability per interface

**Decision.** `Mothership.BlobStore` stores sanitized mail bodies as files on a local directory (`BlobStore__RootPath`, absolute, required). No object store or database.

**Layout and format.**
- Id is the SHA-256 of the exact stored bytes. Events carry it as `sha256:<64 lowercase hex>`; the prefix leaves room for another algorithm later.
- Files live at `sha256/ab/cd/<hex>` (fan-out by the first two byte pairs). Writes go to `tmp/`, are flushed to disk, then renamed into place without overwrite, so readers never see partial files and concurrent writers of the same content both succeed.
- What is stored is the sanitized body the summarizer reads, not the raw MIME, so the hash covers exactly the LLM's input. The store itself is byte-oriented; encoding is the caller's concern (UTF-8 by convention).
- `BlobId` can only be built by parsing or hashing and holds only hex, so a path built from it cannot escape the root.

**Fail closed.**
- Reads re-hash the content and throw `BlobCorruptedException` on mismatch, and on anything larger than `BlobStore__MaxBlobBytes` (default 1 MiB, also enforced on write).
- A missing blob reads as `null`. The summarizer must record that as a failure, not work around it.

**Capabilities.** Three interfaces, each registered on its own: `IBlobWriter` (`AddBlobWriter`, collector), `IBlobReader` (`AddBlobReader`, summarizer) and `IBlobSweeper` (`AddBlobSweeper`, blob sweeper). An app's container cannot resolve a capability it was not granted. In Compose, the summarizer should mount the volume read-only.

**Retention.**
- A blob's age is its last-write time. Writing content that already exists refreshes it, so a body shared by several mails lives as long as the newest one ("time since last referenced").
- `IBlobSweeper.DeleteWrittenBeforeAsync(cutoff)` deletes older blobs and stale temp files and ignores files that do not look like blobs. The blob sweeper runs it with a 30-day retention period (see the entry dated 2026-11-21).
- Accepted race: if the sweeper deletes a blob in the instant a writer refreshes it, the writer may return an id whose blob is gone. The summarizer then records a failure. With retention measured in days this needs the same body to be re-collected at the exact cutoff. Pending confirmation (see TBD).

**Permissions.** On Unix, directories are created `0700` and files `0600`, because bodies are sensitive. Consequences: collector and summarizer must run as the same uid, and a pre-existing root directory (for example a Docker volume) keeps whatever mode it already has; set it by hand. The Compose setup for this is open (see TBD).

**Rejected.**
- S3-compatible stores (MinIO, Garage, SeaweedFS): a service, credentials and a network surface for a few MB of text.
- A Kafka topic with time retention: retention for free, but no random access by hash, so re-summarizing would scan the topic.
- SQLite: works, but adds locking across containers for no gain over immutable files.

**Verified.** Unit tests (`tests/Mothership.BlobStore.Tests`, 31 passing) on macOS: round trip, idempotent and concurrent writes, tamper and size detection, sweep by age, age refresh on rewrite, `0600`/`0700` modes, path-traversal rejection, per-capability registration and options validation. **Not verified:** Linux, Docker volumes, cross-container uid setup, behaviour on network filesystems (rename atomicity is only guaranteed on a single local filesystem).

**Sources.**
- `File.Move(string, string, bool)` throws `IOException` when the destination exists and `overwrite` is false: https://learn.microsoft.com/dotnet/api/system.io.file.move
- `Directory.CreateDirectory(string, UnixFileMode)` applies the mode to all directories it creates: https://learn.microsoft.com/dotnet/api/system.io.directory.createdirectory
- `FileStreamOptions.UnixCreateMode`: https://learn.microsoft.com/dotnet/api/system.io.filestreamoptions.unixcreatemode
- `TimeProvider` (clock abstraction): https://learn.microsoft.com/dotnet/api/system.timeprovider

## 2026-11-15: Mail data in the log is kept forever and protected as a whole

**Decision.** `MailCollected` and `MailSummarized` keep subject, sender, dates and the LLM summary in `mail.events` permanently. We do not encrypt individual fields and do not delete per mail. The whole log is treated as sensitive data and protected at the storage level. Only raw bodies are kept out of the log (blob store, retention-limited).

**Why.**
- Summaries can't be regenerated: LLM output is not reproducible, so the log must hold it for replay to rebuild what was shown.
- A summary carries the essence of the body, so expiring bodies does not make the system forget a mail. We accept that. Bodies go to the blob store for size, a smaller exposure (only the summarizer reads them) and disk usage, not to let the system forget mail.
- This is a single-user, local system. Proton Bridge already holds decrypted mail on the same machine, so the log is not a new class of exposure, only a second copy.

**Protection.**
- Network: Kafka is never exposed beyond the host or Compose network. No published broker port in Compose.
- Disk: full-disk encryption on the host is recommended (FileVault on macOS, LUKS on Linux) but not required. It is not enabled on the current dev machine.
- Logs: the existing rule stands (no bodies, no credentials). Subjects and senders may appear in logs. Logs stay local.

**No backups.** The Kafka volume and blob store are not backed up. Proton is the source of truth for mail, so losing them loses only derived data: re-collecting from Proton and re-summarizing rebuilds it, with new (not identical) summaries. Not backing up also means no extra copies to protect.

**Not covered, accepted.**
- A stolen or lost machine without disk encryption exposes the log, the blob store and Bridge's local data alike.
- Forgetting a specific mail. A mail deleted in Proton stays in Mothership's log.
- Software running as the owner on the same machine can read the log, as it can read Bridge.

**Consequences.**
- Re-summarizing a mail is only possible while its body is still in the blob store. After that it fails and records a failure; it never guesses.
- Nothing in the log may be added "temporarily" on the assumption that it can be removed later.

**Revisit if.** The owner wants per-mail or time-based forgetting, the log leaves this machine (remote broker, any backup), or more than one person uses the system. The preferred next step then is crypto-shredding: encrypt subject, sender and summary with a per-mail key kept outside Kafka, so deleting the key erases the mail from every replay. Time-based retention on `mail.events` is the simpler alternative but gives up the permanent log.

## 2026-11-15: Dev-only exception to FOSS: Aspire's AddKafka

**Decision.** The dev AppHost uses Aspire's `AddKafka` with `WithDataVolume()` and `WithKafkaUI()`. Its image, `confluentinc/confluent-local:8.2.0`, bundles Confluent REST Proxy under the Confluent Community License, which is not FOSS. This is the only exception, and it is dev-only: Compose and every deployed environment run the official `apache/kafka` image.

**Why.** It replaces about 20 lines of hand-written KRaft settings with three calls and gives a Kafka UI for free. The FOSS rule protects what Mothership depends on; a local dev tool that never ships is outside that. The Confluent Community License only restricts offering the software as a competing service, which personal local use does not do.

**Conditions.**
- Dev and deploy run the same Kafka version. `confluent-local:8.2.0` is Kafka 4.2, so Compose pins `apache/kafka:4.2.2`. When Aspire bumps its image, bump Compose with it.
- No app references `Aspire.Confluent.Kafka` or any Aspire package. Apps use plain `Confluent.Kafka` (or `franz-go`) and read `ConnectionStrings__kafka`, which Compose sets by hand.
- Integration tests and Compose run `apache/kafka` with topic auto-creation off, so they, not dev, are the reference for broker behaviour.

**Deviation found while verifying.** Topic auto-creation stays on in dev. Aspire's Kafka health check produces to `healthchecks-topic`. With `KAFKA_AUTO_CREATE_TOPICS_ENABLE=false` the broker never reports healthy and every `WaitFor(kafka)` blocks (observed: unhealthy for 120 s; healthy in 2 s with auto-create on, and `healthchecks-topic` appeared). Apps must still never rely on auto-creation; a misspelled topic would be created silently in dev but fail in tests and Compose.

**Kafka UI.** `kafbat/kafka-ui:v1.5.0` (Apache-2.0), dev only.

**Revisit if.** Aspire lets the health check be replaced or pointed at an existing topic, or switches to a FOSS image. Then turn auto-create off in dev too.

**Sources.**
- Aspire Kafka hosting (`AddKafka`, `WithKafkaUI`, `WithDataVolume`; image is for local experimentation only): https://aspire.dev/integrations/messaging/apache-kafka/apache-kafka-host/
- Injected variables (`ConnectionStrings__kafka`, `KAFKA_HOST`, `KAFKA_PORT`): https://aspire.dev/integrations/messaging/apache-kafka/apache-kafka-connect/
- Health check registration: https://github.com/dotnet/aspire/blob/main/src/Aspire.Hosting.Kafka/KafkaBuilderExtensions.cs
- `confluent-local` licences: https://docs.confluent.io/platform/current/installation/docker/image-reference.html
- Confluent Platform 8.2 is Kafka 4.2: https://docs.confluent.io/platform/current/installation/versions-interoperability.html
- kafbat/kafka-ui licence: https://github.com/kafbat/kafka-ui

## 2026-11-15: Apache Kafka instead of NATS JetStream

**Decision.** The central event log is Apache Kafka 4.2 (KRaft mode, single node), matching the Kafka version of the dev image (see the entry above). It replaces NATS JetStream and supersedes the JetStream entry below.

**Why.** The owner wants to learn the log most of the industry uses. JetStream fits the requirements more directly, so this is a deliberate trade of convenience for learning value. It is still FOSS: Kafka and its clients are Apache 2.0 or BSD.

**What we give up compared with JetStream, and how we cover it.**
- *Server-side filtering by subject.* Kafka has none. All mail events go to one topic and consumers skip types they do not handle.
- *Bounded redelivery (`MaxDeliver`).* Kafka consumer groups track an offset, not per-message acks. Each consumer retries in-process a bounded number of times, then writes the event to a dead-letter topic, logs it and commits past it. Known gap: an event that crashes the process (not just throws) restarts the in-process counter. Share groups (KIP-932) add per-message acks, but they give up ordering, so we do not use them.
- *Last message by subject.* Replaced by a compacted topic keyed by account (see "Log layout").
- *Content-keyed dedup (`Nats-Msg-Id`).* Kafka's idempotent producer only removes retries within one producer session. Consumers were already required to be idempotent by mail id, so nothing new is needed.
- *Footprint.* A JVM broker (~240 MB image, several hundred MB RAM) instead of one small Go binary.

**Broker image.** Compose and tests: `apache/kafka:4.2.2` (the official ASF image). Dev AppHost: Aspire's `AddKafka` under the dev-only exception above.

**Log layout.**
- `mail.events`: every mail event type (`MailCollected`, `MailSummarized`, `SummarizationFailed`). One partition, so the whole log has one order and replay is trivial at personal-mail volume. Record key is the mail id, so per-mail order holds if partitions are ever added. `retention.ms=-1`, `retention.bytes=-1`: this is the permanent log.
- `mail.collector-state`: compacted (`cleanup.policy=compact`), key is the account. The collector reads it to the end on startup to get its last poll state. Only the latest state per account is kept; that is acceptable for a checkpoint.
- `mail.events.dead-letter`: poison events, with the source offset and error in headers. Permanent retention.
- Topic names use dots and hyphens, never underscores (Kafka warns that `.` and `_` collide in metric names).
- `auto.create.topics.enable=false` in Compose and tests. Topics are created by an explicit one-shot init step (dev and Compose) using `kafka-topics.sh --if-not-exists`. Apps never create topics. (Dev leaves auto-create on; see the exception above.)

**Record format.** The value is the JSON event (the contract is unchanged). Headers: `event-type` (for skipping without parsing) and `event-id`, a deterministic id such as `<mailId>.collected`. Producers enable idempotence explicitly.

**Consumers.**
- Each consumer app is a consumer group named after the app. Auto-commit of unprocessed offsets is off: an offset is committed only after its event is handled (at-least-once).
- `DigestProjector` uses no consumer group. Its model is in memory, so it reads `mail.events` from the earliest offset on every start. Startup is the replay.
- Rebuilding another app is an explicit offset reset: `kafka-consumer-groups.sh --reset-offsets --to-earliest --group <app> --topic mail.events --execute`, with the app stopped.

**Clients (not added yet; verify versions when they are).**
- .NET: `Confluent.Kafka` (Apache-2.0, wraps librdkafka; 2.16.0 at time of writing).
- Go: `github.com/twmb/franz-go` (BSD-3-Clause, pure Go, no cgo; includes `kadm` for admin). Chosen over `confluent-kafka-go` to avoid cgo in the frontend build.

**Configuration.** Apps read `ConnectionStrings__kafka` (bootstrap servers, for example `localhost:9092`). Aspire injects it in dev; Compose sets it by hand.

**Revisit if.** Volume ever needs more than one partition. Adding partitions to an existing topic changes which partition a key maps to, so a mail's later events could land on a different partition than its earlier ones. Do it by creating a new topic and migrating, not by `--alter`.

**Verified.** `apache/kafka:4.4.0` started in Docker in single-node KRaft mode; topics with the settings above were created and survived a restart on a named volume. `4.2.2` (the pinned version) has not been run yet, nor has any client code or Compose file.

**Sources.**
- Kafka releases (4.2.2, 2026-09-29): https://kafka.apache.org/community/downloads/
- Official image and `KAFKA_*` env convention: https://hub.docker.com/r/apache/kafka
- Kafka 4.0 removed ZooKeeper; share groups (KIP-932) early access: https://blog.2minutestreaming.com/p/apache-kafka-4-0-release
- Confluent.Kafka: https://www.nuget.org/packages/Confluent.Kafka
- franz-go: https://github.com/twmb/franz-go

## 2026-11-14: NATS JetStream instead of KurrentDB (superseded 2026-11-15 by Kafka)

**Decision.** The central event log is NATS JetStream, not KurrentDB.

**Why.**
- The goal is FOSS. KurrentDB is source-available, not open source. NATS server and the NATS.Net client are Apache 2.0.
- The log is meant to be a generic, decoupled event stream for N apps, not an event-sourcing store for entities. Apps share only subject names and event contracts, and clients exist for many languages.
- JetStream provides what we need: durable file-backed streams, replay from the start, durable consumers with server-tracked positions, explicit ack with bounded redelivery, and `Nats-Msg-Id` deduplication.

**Rejected.** Marten (an event-sourcing library tied to its own Postgres schema, which couples every reader to it). RabbitMQ Streams (works, but less convenient for per-subject reads). Kafka (too heavy for a personal system). Redpanda (BSL, not FOSS). Old BSD-licensed EventStoreDB (unmaintained).

**Trade-offs.**
- No built-in projections or category streams. Projections already live in our apps.
- Deduplication only works within the duplicate window (2 minutes by default), so consumers must be idempotent.
- Retention and storage are set explicitly: file storage and no limits, because this is the permanent log.

**Sources.**
- NATS server license: https://github.com/nats-io/nats-server/blob/main/LICENSE
- NATS.Net (Apache-2.0, 3.3.2): https://www.nuget.org/packages/NATS.Net
- Publishing and deduplication: https://docs.nats.io/learn/jetstream/publishing
- Aspire hosting (13.6.5, `AddNats`, `WithJetStream`, `WithDataVolume`): https://github.com/dotnet/aspire/blob/main/src/Aspire.Hosting.Nats/NatsBuilderExtensions.cs

## 2026-11-14: No stream per mail

*Written for JetStream. Under Kafka (2026-11-15) the same reasoning gives one topic, `mail.events`, with the event type in a header and the mail id as the record key; polling state moved to the compacted `mail.collector-state` topic.*

**Decision.** One stream, `MAIL`. Subjects name event types (`mail.collected`, `mail.summarized`, `mail.summarization-failed`). The mail id is in the payload.

**Why.** Stream-per-mail is an event-sourcing pattern. It pays off when you load one entity's history to make a decision and need per-entity optimistic concurrency. We do neither:
- Each event type has a single writer (the collector writes `collected`, the summarizer writes `summarized`), so there are no concurrent writers to guard against.
- Consumers read the whole log by event type. Nobody loads "one mail".
- Duplicates are already handled by a deterministic `Nats-Msg-Id`, the collector's polling checkpoint, and idempotent consumers.

**Kept.** A per-account subject for polling state (`mail.polled.<account>`), because the collector reads its last state with a last-message-by-subject get.

**Revisit if.** An app needs to load a single mail's full history, or two apps write the same event type for the same mail.

## 2026-11-14: Polyglot apps, Go frontend, .NET 11

**Decision.**
- Apps may use different languages. Each choice is recorded here.
- `DigestProjector` is Go with templ and htmx. The owner wants to explore this stack. Alpine was dropped (see the next entry).
- C# projects target .NET 11. An LTS release is not required.

**Consequences.**
- The JSON wire format is the event contract. `Mothership.Contracts` is only the C# binding of it. The Go app defines its own types, and both languages' tests read the same sample events.
- The old "no JavaScript" rule is replaced by a narrower one: only vendored htmx, a CSP with `script-src 'self'` and no `'unsafe-eval'`, htmx eval and script tags disabled, and email-derived data never placed in attributes that a script evaluates.

**Sources.**
- htmx security (`htmx.config.allowEval`, `htmx.config.allowScriptTags`): https://htmx.org/docs/#security

## 2026-11-15: No Alpine for now; read-only frontend

**Decision.**
- The frontend uses htmx plus native HTML and CSS (`<details>`, `popover`, `:has()`). No Alpine.
- If client-side state is ever genuinely needed, add Alpine's CSP build (`@alpinejs/csp`), never the standard build.
- The frontend serves GET endpoints only, and no request changes state.

**Why.**
- The page is a read-only digest: expand, filter, refresh. Native HTML, CSS and htmx cover that, and a smaller surface beats guarding a larger one.
- Standard Alpine turns attribute text into code with `new Function`, which requires `'unsafe-eval'` in the CSP. Its safety would then depend on never building an expression from email data, which is a discipline rule, not a structural one. The CSP build parses a limited expression syntax itself and needs no `'unsafe-eval'`.
- With GET only, injected `hx-*` attributes can only re-read what is already visible.

**Revisit if.**
- An interaction needs real client-side state: add the Alpine CSP build and record which interaction needed it.
- Re-summarizing should be triggered from the page. That request is low risk (it appends events and costs LLM time), but it is the first state-changing request. It would need CSRF protection, should publish a request event rather than call the summarizer directly, and should be recorded here.

**Sources.**
- Alpine CSP build (the standard build needs `'unsafe-eval'`; CSP build syntax limits): https://alpinejs.dev/advanced/csp

## 2026-11-15: IMAP TLS is pinned; plain IMAP only in Development

**Decision.**
- `Imap__UseTls` defaults to `true`. The collector then uses STARTTLS and accepts the server certificate only if its SHA-256 fingerprint equals `Imap__CertificateFingerprint` (64 hex characters).
- `Imap__UseTls=false` (plain IMAP, for GreenMail) is rejected at startup in every environment except `Development`.
- There is no "accept any certificate" option. The only alternative to pinning is no TLS, and that is Development only.
- `ImapSettingsValidator` checks all of this through `ValidateOnStart`, so bad settings stop the app before it connects.

**Why.**
- Bridge uses a self-signed certificate, so normal chain validation cannot work. Pinning is the narrow replacement.
- Allowing plain IMAP only in `Development` (rather than rejecting it only in `Production`) means an unset, misspelled or custom environment name fails closed. An unset environment is `Production` in the generic host.
- Removing the accept-any option is a smaller surface than guarding it.

**Not verified.**
- Against the real Proton Bridge: its STARTTLS default and how its certificate fingerprint is best obtained.

## 2026-11-16: Collector checks message size before downloading

**Decision.**
- Before downloading, the collector asks the server for each message's size (`FETCH RFC822.SIZE`, MailKit `FetchAsync` with `MessageSummaryItems.Size`).
- Messages larger than `Imap__MaxMessageBytes` (default 25 MiB) are not downloaded. A message whose size the server does not report is treated the same way (fail closed).
- This limit protects the collector's memory. It is separate from `BlobStore__MaxBlobBytes`, which limits what is stored.

**Why.** `GetStreamAsync` downloads the whole message, attachments included, into memory. Without a limit, one large mail could exhaust memory or stop a poll.

**Known gaps.**
- ~~A skipped message is only logged (uid and size, no content).~~ Resolved 2026-11-21: it is recorded as `MailSkipped`.
- The limit trusts the size the server reports. The download itself is not capped.
- ~~The collector still stores the raw message.~~ Resolved 2026-11-21: the raw message is no longer kept; the blob is the sanitized body (see "Collector sanitizes the body before storing it").

**Verified.** Builds against MailKit 5.0.0; the API was checked with dotnet-inspect. **Not verified:** no tests yet (there is no collector test project), not run against GreenMail or the real Proton Bridge.

## 2026-11-16: Attachment metadata is extracted by code and carried in the event

**Decision.**
- The collector lists each mail's attachments as metadata only (file name, declared content type, decoded size) and puts them on the collected event as `attachments: { count, items[] }`. Attachment content is never stored or passed on.
- An attachment is a part with `Content-Disposition: attachment` (MimeKit's `MimeMessage.Attachments`, checked in MimeKit.Core 5.0.0 with dotnet-inspect). Inline parts such as newsletter logos are not counted. A file sent without that header is not counted either.
- At most 20 items are listed; `count` is always the full number.
- File names are sender-controlled. They pass through `TextSanitizer` (drop Unicode Cf, Cc, Co and Cs, cap at 100 characters), and an empty result becomes null. They stay untrusted data: escaped when rendered, and neutralized like the body before they go into a prompt.
- Content types are sender-declared labels. A value that is not `type/subtype` in RFC 6838 restricted-name characters becomes `unknown`.
- Size is the decoded size, measured with MimeKit's `MeasuringStream`. Null for an attached message (not a single file part).

**Why in the event, not in the body text.** Attachments are facts about the mail, like sender and subject, which always come from code. As a structured field, the overview can show them without the LLM, and the summarizer can add them to the prompt as context.

**Open.**
- The summarizer does not exist yet. When it builds the prompt, it adds an attachments section and the prompt version is bumped.
- ~~The event type still lives in the collector, not in `Mothership.Contracts`.~~ Resolved 2026-11-21: `MailCollected` is in `Mothership.Contracts`.

**Verified.** Unit tests in `tests/Mothership.Collector.Tests` (sanitizer, content-type shape, inline vs attachment, encoded hostile name, list cap). **Not verified:** real mail from Proton Bridge, attachments without a Content-Disposition header.

## 2026-11-21: Collector sanitizes the body before storing it

**Decision.**
- `BodySanitizer.Sanitize(textBody, htmlBody)` turns the body into capped plain text in the collector. The blob is that text (UTF-8), not the raw message, so every consumer reads the same safe text and the blob hash covers exactly what the LLM is given.
- When a mail has an HTML part, it is used and the text part is ignored. The HTML part is what a mail client displays, and the two parts can differ, so a text part could carry content the reader never sees.
- HTML is parsed with AngleSharp 1.10.5 (MIT, no dependencies), checked with dotnet-inspect. An HTML5-compliant parser builds the same element tree as a mail client, including for unclosed and misnested tags; MimeKit's `HtmlTokenizer` was not used because deciding what is hidden needs that tree. The parser caps nesting at 512.
- Dropped: `head`, `title`, `script`, `style`, `template`, embedded and media elements (`iframe`, `object`, `svg`, `img` and similar), `select`, comments, and elements that are hidden by the `hidden` attribute or by an inline style (`display:none`, `visibility:hidden`, `mso-hide:all`, opacity below 0.1, font size 0 or below 3px/3pt, zero height or width with `overflow:hidden`, text-indent or offsets of -500 or less). An inline style containing a backslash (a CSS escape) counts as hidden. Attributes are never read except `hidden` and `style`, so link targets and image sources are never extracted.
- Text processing, in order: line breaks kept and other whitespace turned into spaces; Unicode Cf, Cc, Co and Cs stripped per line (lone surrogates become U+FFFD); NFKC normalization; URLs (`scheme://`, `www.`, `mailto:`, and host names followed by a path) replaced with `[link]`; spaces collapsed, lines trimmed, at most one empty line in a row; result capped at 20,000 characters. Input is cut to 1,000,000 characters before any processing.
- Stripping runs before URL matching so that a zero-width character cannot split a URL, and NFKC folds fullwidth look-alikes before URL matching.
- The regexes use `RegexOptions.NonBacktracking`, which keeps matching linear in the input length.
- `<` and `>` are not neutralized here. That depends on the prompt format and belongs to the summarizer.
- `BodySanitizer.Version` (now 1) changes whenever the output for the same input changes. It is meant to be recorded on the collected event. A re-sanitize is a re-collect from IMAP, not a rewrite of stored blobs.

**Known gaps.** Hiding is detected from inline styles only. Not detected: classes hidden by a `<style>` sheet, text coloured like its background, `clip`, `transform`, and similar. Sanitizing reduces hidden content in the prompt; the model having no tools and no authority is what limits the damage if some gets through.

**Verified.** Unit tests in `tests/Mothership.Collector.Tests/BodySanitizerTests.cs` (hostile markup, hidden-element styles, unclosed markup, URL forms including zero-width and fullwidth, unsafe characters, layout, caps, deep nesting); 90 collector tests pass on macOS. **Not verified:** real mail from Proton Bridge, the dev fixtures, large real-world newsletters, and whether 20,000 characters suits the summarizer's context window.

## 2026-11-21: Blob sweeper app deletes bodies after 30 days

**Decision.**
- A separate app, `Mothership.BlobSweeper`, is the only app granted `IBlobSweeper`. It has no Kafka, IMAP or LLM access, only the blob store directory.
- It deletes blobs not written for `Retention__Days` days (default 30), once at startup and then every `Retention__SweepIntervalHours` hours (default 24). Both must be at least 1, checked at startup.
- It is a long-running worker with a `PeriodicTimer` driven by `TimeProvider`, not a one-shot command, so Compose runs it like any other app and no scheduler is needed. `PeriodicTimer(TimeSpan, TimeProvider)` checked in .NET 11 with dotnet-inspect.
- A failed sweep is logged as an error and the next sweep runs as scheduled. Each sweep logs the number of blobs deleted and the cutoff.

**Why a separate app.** Deleting is a capability of its own. Giving it to the collector or summarizer would quietly widen an app that already handles mail content or credentials.

**Why 30 days.** The blob store is a cache of Proton, which remains the source of truth. A body is needed to summarize a mail and possibly to re-summarize it soon after. After that, the summary and metadata in the log are enough, and a body that is still in Proton can be re-collected.

**Consequences.**
- Re-summarizing a mail older than 30 days requires re-collecting it from IMAP first.
- The sweeper must run as the same uid as the collector and summarizer (files are `0600`) and mount the blob volume read-write.
- Deletions are logged but not recorded as events. Recording them would need Kafka access, which the sweeper does not have.

**Verified.** Unit tests in `tests/Mothership.BlobSweeper.Tests` (cutoff, logging, failure handling, cancellation, validation) and a registration test in `tests/Mothership.BlobStore.Tests`. Started once on macOS in Development; it swept with a 30-day cutoff. **Not verified:** a sweep that deletes real blobs end to end, Docker, Compose volumes and uids.
