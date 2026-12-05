# Contracts

The event contract is the JSON wire format. `samples/` holds one complete event per type and schema version, named `<EventType>.v<schemaVersion>.json`.

Each language's tests read these files:

- C#: `tests/Mothership.Contracts.Tests` deserializes each sample into its `Mothership.Contracts` type, serializes it again and expects the same JSON.
- Go: `src/Mothership.Web/events` decodes each sample, encodes it again and expects the same field names.

To change an event, change its sample first, then make both test suites pass. Changes are additive only.
