# Backlog

Ideas and decisions not yet scheduled. Move an item into a phase when it is picked up, and record the outcome in `docs/decisions.md`.

## Schema registry

Add a schema registry for the event contracts on `mail.events`.

- [ ] Choose between **Apicurio Registry** and **Karapace**.
  - Compare: license (must be FOSS), Kafka-native serdes and compatibility with a plain JSON wire format, support for JSON Schema (events are JSON, not Avro), compatibility rule enforcement (additive-only changes), operational footprint in Compose and in the Aspire dev environment, and support from the Go frontend (`DigestProjector`).
  - Verify each option against its current official docs before deciding (see "Before you write code" in `CLAUDE.md`).
  - Record the choice and the reasons in `docs/decisions.md`.
- [ ] Add the chosen registry to the dev environment (AppHost) and to the hand-written Compose file, with no dependency of any app on Aspire.
- [ ] Register schemas for the existing event types and set the compatibility mode to match the "additive-only" rule.
- [ ] Decide how apps use it (validate on produce, on consume, or only in CI and tests) without making a new hard runtime dependency, and keep failures closed.
- [ ] Update `docs/architecture.md` and the event contract notes.
