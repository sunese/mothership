# Backlog

Ideas and decisions not yet scheduled. Move an item into a phase when it is picked up, and record the outcome in `docs/decisions.md`.

## Next

### Summarizer and summaries on the page

Decided: C#, Ollama only through `Llm__Endpoint` and `Llm__Model`, no cloud, no fallback, and the output fields (see the 2026-12-05 entries in `docs/decisions.md`).

- [x] Dev model and Ollama: native Ollama on the Mac with `qwen3.5:9b`, wired into the AppHost (see "Dev uses native Ollama on the Mac with qwen3.5:9b").
- [x] Injected content: a decision model (`pplx-decider-flash`) supplies the typed fields and flags phishing and AI instructions; flagged mail shows a warning and hides its summary (see "A decision model supplies the typed fields").
- [x] Wire `Llm__DecisionModel=pplx-decider-flash` into the AppHost.
- [x] Build the summarizer, with the local-network guard on every connection (see "How the summarizer runs").
- [x] Add sample events for both to `contracts/samples/`, with C# and Go tests.
- [x] Run the `10-prompt-injection.eml` fixture through the real models: valid output, correct summary, `aiInstructions` set.
- [x] Teach `Web` both events: show summary, category, urgency and an "action needed" marker on each row, a warning (with the summary hidden) for mail flagged as phishing or containing AI instructions, "Not summarized yet" before a summary exists, and "Summary failed" after `SummarizationFailed`. The original text stays behind "Show original".
- [x] Integration tests for the summarizer against a real broker: `SummarizationFailed` with Ollama stopped, and a poison event dead-lettered and committed past (see "Integration tests run the built apps against Testcontainers and a stub Ollama").
- [x] Telemetry for the summarizer: traces, GenAI metrics and logs, without mail text (see "How the summarizer runs").

## Small fixes

- [ ] **Dev Kafka image has moved.** Aspire's `AddKafka` now runs `confluentinc/confluent-local:8.4.0`, but `docs/decisions.md` ("Dev-only exception to FOSS: Aspire's AddKafka") says `8.2.0` (Kafka 4.2) and requires Compose to follow Aspire's image. Compose and tests run `apache/kafka:4.2.2`. Check which Kafka version `8.4.0` contains, then either pin the dev image or bump Compose and tests, and update the decision.
- [x] **Date shifts on rows with attachments.** Date and attachment label are now grouped on the right.
- [ ] **No favicon.** The browser requests `/favicon.ico` and gets a 404. Add one under `static/` and link it.
- [ ] **OTLP endpoint is not checked in the collector.** The summarizer checks it (`OtlpEndpoints`); the collector still exports telemetry to any `OTEL_EXPORTER_OTLP_ENDPOINT`. Reject one outside the local network at startup, as "Mail data never leaves the local network" in `docs/decisions.md` requires.

## Deferred

### Further sources

Mail is the first source. Each new source is its own collector app with its own topics and events (see "Mail is the first source; each source is its own collector app" in `docs/decisions.md`). Build none before phase 1 is done.

Questions every new source must answer before it is built:

- [ ] **Network.** Is the source read on the local network, or does it need the internet? An internet source needs its own decision (see the "Local network only" principle in `CLAUDE.md`).
- [ ] **Read-only access.** Which narrowest credential or API reads it without being able to change it?
- [ ] **Item id.** A deterministic id that survives re-reading, like `<accountId>-<uidValidity>-<uid>` for mail.
- [ ] **Sanitizing.** What turns the content into capped plain text, and which hostile fixtures test it.
- [ ] **Summarizing.** Which decision-model questions and output fields fit this source, and whether it shares the summarizer with mail.
- [ ] **Page.** How its items appear in `Web` next to mail.

Candidates:

- **Calendar.** Upcoming events, conflicts and changes, summarized into a daily picture. Verify how a Proton Calendar can be read locally and read-only (Proton Bridge, an ICS share link or an export); a share link is an internet source. Invitations that arrive by mail are already seen by the mail collector.
- **RSS and Atom feeds.** Summarize new items and flag those the owner is likely to find interesting.
  - [ ] Interests: the owner writes what they care about in a versioned file (not edited through `Web`, which is GET-only). The decision model scores each item against it; code applies the threshold. Record the interests version on each event, like `promptVersion`. A changed interests file does not rescore old items; rescoring is an explicit command.
  - [ ] Internet access: fetching feeds breaks "every endpoint is on the local network". Decide the exception: a feed list in configuration, HTTPS only, no redirects to private addresses, size and time limits, conditional GET, and no access to any other source's topics.
  - [ ] Links: an item's article link is the point of a feed, but `CLAUDE.md` forbids links derived from source content. Decide whether and how a feed link may be shown.
- **Document folder.** A local folder where the owner drops scanned letters and PDFs. Local only. Needs text extraction (and OCR for scans), with the same sanitizing and caps as mail.
- **Bank and card transactions.** CSV or CAMT exports dropped in a local folder, summarized into unusual or recurring charges. No bank API: that needs internet access and credentials that can do more than read.
- **Home Assistant.** Events from a Home Assistant instance on the local network (for example a door left open or a device offline), Verify whether its tokens can be limited to reading.
- **GitHub notifications.** Mentions, review requests and failed runs, through a token limited to reading notifications. An internet source.

### Closet desktop as the Ollama machine

Ryzen 7 2700X, 16 GB, GTX 1070 Ti (8 GB). Ollama supports the card with NVIDIA driver 570 or newer. Candidate model `qwen3.5:9b` (6.6 to 7.6 GB, may not fit with long mails), fallback `qwen3.5:4b`. Needs Ollama listening on the local network and `Llm__Endpoint` pointed at it.

### Fallback to a second local Ollama endpoint

Possible feature: when the configured Ollama machine (for example the desktop) is unreachable, try a second endpoint (for example this computer) before appending `SummarizationFailed`. Both endpoints must be on the local network. Record which endpoint and model produced each summary. Decided against for now: see "The summarizer is C# and calls Ollama on a configured endpoint" in `docs/decisions.md`.

### Schema registry

Decided against for now: see "The contract is tested with shared sample events; no schema registry" in `docs/decisions.md`. Pick this up only when its "Revisit if" condition holds (an app moves to another repository, or someone else writes producers).

When it does:

- [ ] Choose between **Apicurio Registry** and **Karapace**.
  - Compare: license (must be FOSS), Kafka-native serdes and compatibility with a plain JSON wire format, support for JSON Schema (events are JSON, not Avro), compatibility rule enforcement (additive-only changes), operational footprint in Compose and in the Aspire dev environment, and support from the Go frontend (`Web`).
  - Verify each option against its current official docs before deciding (see "Before you write code" in `CLAUDE.md`).
  - Record the choice and the reasons in `docs/decisions.md`.
- [ ] Add the chosen registry to the dev environment (AppHost) and to the hand-written Compose file, with no dependency of any app on Aspire.
- [ ] Register schemas for the existing event types and set the compatibility mode to match the "additive-only" rule.
- [ ] Decide how apps use it (validate on produce, on consume, or only in CI and tests) without making a new hard runtime dependency, and keep failures closed.
- [ ] Keep the shared sample tests in `contracts/samples/` as the build-time check.
