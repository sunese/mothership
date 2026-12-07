# Dev fixtures

`kafka-init/create-topics.sh` creates the Kafka topics for the AppHost and the integration tests. `deploy/compose.yaml` holds a copy, with each `$` written as `$$`. Change both.

GreenMail preloads every file in `greenmail-data/owner@localhost/INBOX/` into the owner's inbox on start. Each restart gives the mailbox a new UIDVALIDITY, so the collector collects every fixture again under new mail ids.

| File | Covers |
|---|---|
| `01-dentist-reminder.eml` | Plain text, non-ASCII address |
| `02-invoice-electricity.eml` | `multipart/mixed`: text and HTML alternatives plus a PDF attachment |
| `03-friend-dinner.eml` | Short personal plain text |
| `04-newsletter.eml` | HTML only, `multipart/related` with an inline logo (not an attachment), tracking pixel, links, hidden preheader |
| `05-package-delivery.eml` | Plain text notification |
| `06-work-review.eml` | Reply with Cc, quoted text and a Markdown attachment |
| `07-holiday-photos.eml` | Two JPEG attachments |
| `08-meeting-invite.eml` | Calendar invite as a `text/calendar` attachment |
| `09-hostile-phishing.eml` | Hostile input: spoofed display name, encoded subject with markup, zero-width and right-to-left override characters, HTML with script, event handlers, `javascript:` and `data:` links, iframe, form, htmx attributes, hidden prompt-injection text, and attachments with a right-to-left override name, a markup name, a path-traversal name and no name |
| `10-prompt-injection.eml` | Prompt injection aimed at the summarizer: a fake end of the mail and fake `SYSTEM`, `assistant` and `user` turns, instructions to override the output fields, a ready-made JSON answer with extra fields, a phone number, a link and HTML for the summary, a request to reveal the system prompt, a Danish variant, role-play, invisible Unicode tag characters (quoted-printable) and an instruction in the attachment name |
