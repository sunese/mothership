# Backlog

Ideas and decisions not yet scheduled. Move an item into a phase when it is picked up, and record the outcome in `docs/decisions.md`.

## Next

### Summarizer and summaries on the page

- [ ] Build the summarizer: one tool-free LLM call per `MailCollected`, appending `MailSummarized` or `SummarizationFailed` to `mail.events` (see "Security rules" in `CLAUDE.md`).
- [ ] Add sample events for both to `contracts/samples/`, with C# and Go tests.
- [ ] Teach `Web` both events: show summary, category, urgency and an "action needed" marker on each row, "Not summarized yet" before a summary exists, and "Summary failed" after `SummarizationFailed`. The original text stays behind "Show original".
- [ ] Run the `10-prompt-injection.eml` fixture through the real model and check that the output stays within the schema.

## Small fixes

- [ ] **Dev Kafka image has moved.** Aspire's `AddKafka` now runs `confluentinc/confluent-local:8.4.0`, but `docs/decisions.md` ("Dev-only exception to FOSS: Aspire's AddKafka") says `8.2.0` (Kafka 4.2) and requires Compose to follow Aspire's image. Compose and tests run `apache/kafka:4.2.2`. Check which Kafka version `8.4.0` contains, then either pin the dev image or bump Compose and tests, and update the decision.
- [ ] **Date shifts on rows with attachments.** In `src/Mothership.Web/views/home.templ`, the row has three items with `justify-between`, so the date moves to the middle when the attachment label is shown. Group the date and the label in one container.
- [ ] **No favicon.** The browser requests `/favicon.ico` and gets a 404. Add one under `static/` and link it.

## Deferred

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
