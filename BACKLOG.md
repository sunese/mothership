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
