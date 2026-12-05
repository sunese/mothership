// Package inbox is the in-memory read model of mail events.
package inbox

import (
	"cmp"
	"encoding/json"
	"errors"
	"fmt"
	"slices"
	"sync"
	"time"

	"mothership/web/events"
)

// Mail is one mail as shown on the page.
type Mail struct {
	ID      string
	Subject string // Empty if the mail has none.
	From    string // Empty if the mail has none.
	SentAt  time.Time
	// Body is the sanitized plain text, empty for a skipped mail.
	Body string
	// Skipped is true if the mail was found but not downloaded.
	Skipped    bool
	SkipReason events.SkipReason
	// Attachments is the number of attachments, 0 for a skipped mail.
	Attachments int
}

// Inbox holds the latest state of every mail, keyed by mail id. It is safe
// for concurrent use.
type Inbox struct {
	mu    sync.RWMutex
	mails map[string]Mail
}

// New returns an empty Inbox.
func New() *Inbox {
	return &Inbox{mails: map[string]Mail{}}
}

// Apply updates the inbox with one event. Unknown event types are ignored.
// Applying the same event again leaves the inbox unchanged.
func (in *Inbox) Apply(eventType string, value []byte) error {
	var m Mail
	switch eventType {
	case events.MailCollectedType:
		var e events.MailCollected
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		m = Mail{
			ID:          e.MailID,
			Subject:     deref(e.Subject),
			From:        deref(e.From),
			SentAt:      e.SentAt,
			Body:        e.Body,
			Attachments: e.Attachments.Count,
		}
	case events.MailSkippedType:
		var e events.MailSkipped
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		m = Mail{
			ID:         e.MailID,
			Subject:    deref(e.Subject),
			From:       deref(e.From),
			Skipped:    true,
			SkipReason: e.Reason,
		}
		if e.SentAt != nil {
			m.SentAt = *e.SentAt
		}
	default:
		return nil
	}
	if m.ID == "" {
		return errors.New("event has no mail id")
	}

	in.mu.Lock()
	defer in.mu.Unlock()
	in.mails[m.ID] = m
	return nil
}

// Mails returns every mail, newest first. Mails without a date come last.
// Ties are ordered by id, so the order is deterministic.
func (in *Inbox) Mails() []Mail {
	in.mu.RLock()
	mails := make([]Mail, 0, len(in.mails))
	for _, m := range in.mails {
		mails = append(mails, m)
	}
	in.mu.RUnlock()

	slices.SortFunc(mails, func(a, b Mail) int {
		if c := b.SentAt.Compare(a.SentAt); c != 0 {
			return c
		}
		return cmp.Compare(a.ID, b.ID)
	})
	return mails
}

func deref(s *string) string {
	if s == nil {
		return ""
	}
	return *s
}
