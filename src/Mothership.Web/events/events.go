// Package events is the Go binding of the mail event contract. The contract
// is the JSON wire format; see contracts/samples in the repository root.
package events

import "time"

// Topic is the permanent log of every mail event. Record key is the mail id.
const Topic = "mail.events"

// Kafka record header names. Values are UTF-8 strings.
const (
	HeaderEventType = "event-type"
	HeaderEventID   = "event-id"
)

// Values of the event-type header.
const (
	MailCollectedType = "MailCollected"
	MailSkippedType   = "MailSkipped"
)

// MailCollected is appended when a mail was read from the inbox.
type MailCollected struct {
	SchemaVersion        int             `json:"schemaVersion"`
	EventID              string          `json:"eventId"`
	MailID               string          `json:"mailId"`
	AccountID            string          `json:"accountId"`
	OccurredAt           time.Time       `json:"occurredAt"`
	RecordedAt           time.Time       `json:"recordedAt"`
	CorrelationID        string          `json:"correlationId"`
	CausationID          string          `json:"causationId"`
	UIDValidity          uint32          `json:"uidValidity"`
	UID                  uint32          `json:"uid"`
	Subject              *string         `json:"subject"`
	From                 *string         `json:"from"`
	SentAt               time.Time       `json:"sentAt"`
	Body                 string          `json:"body"`
	BodySanitizerVersion int             `json:"bodySanitizerVersion"`
	Attachments          MailAttachments `json:"attachments"`
}

// MailAttachments is the attachment metadata of a collected mail.
type MailAttachments struct {
	// Count includes attachments not listed in Items.
	Count int              `json:"count"`
	Items []MailAttachment `json:"items"`
}

// MailAttachment describes one attachment.
type MailAttachment struct {
	FileName    *string `json:"fileName"`
	ContentType string  `json:"contentType"`
	SizeBytes   *int64  `json:"sizeBytes"`
}

// MailSkipped is appended when a mail was found but not downloaded. Its
// metadata comes from the IMAP envelope; there is no body.
type MailSkipped struct {
	SchemaVersion int        `json:"schemaVersion"`
	EventID       string     `json:"eventId"`
	MailID        string     `json:"mailId"`
	AccountID     string     `json:"accountId"`
	OccurredAt    time.Time  `json:"occurredAt"`
	RecordedAt    time.Time  `json:"recordedAt"`
	CorrelationID string     `json:"correlationId"`
	CausationID   string     `json:"causationId"`
	UIDValidity   uint32     `json:"uidValidity"`
	UID           uint32     `json:"uid"`
	Reason        SkipReason `json:"reason"`
	SizeBytes     *int64     `json:"sizeBytes"`
	MaxBytes      int64      `json:"maxBytes"`
	Subject       *string    `json:"subject"`
	From          *string    `json:"from"`
	SentAt        *time.Time `json:"sentAt"`
}

// SkipReason says why a mail was not downloaded.
type SkipReason string

const (
	// SkipTooLarge means the server reported a size above MaxBytes.
	SkipTooLarge SkipReason = "TooLarge"
	// SkipSizeUnknown means the server did not report a size.
	SkipSizeUnknown SkipReason = "SizeUnknown"
)
