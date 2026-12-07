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
	Summary     Summary
}

// SummaryState says whether a mail has a summary.
type SummaryState int

const (
	// SummaryPending means no summary event has been seen yet.
	SummaryPending SummaryState = iota
	// SummaryRunning means the summarizer has started and no result is in yet.
	SummaryRunning
	// SummaryDone means the mail was summarized.
	SummaryDone
	// SummaryFailed means summarizing failed.
	SummaryFailed
)

// Summary is the summarizer's result for one mail. The fields other than
// State are set only when State is SummaryDone. Text is untrusted.
type Summary struct {
	State          SummaryState
	Text           string
	Category       string
	Urgency        string
	ActionNeeded   bool
	Phishing       bool
	AIInstructions bool
}

// Flagged reports whether the mail may be phishing or contains instructions
// aimed at an AI. A flagged mail's summary is not shown.
func (s Summary) Flagged() bool {
	return s.Phishing || s.AIInstructions
}

// Inbox holds the latest state of every mail, keyed by mail id. It is safe
// for concurrent use.
type Inbox struct {
	mu        sync.RWMutex
	mails     map[string]Mail
	summaries map[string]Summary
	// changed is closed and replaced when an event is stored.
	changed chan struct{}
}

// New returns an empty Inbox.
func New() *Inbox {
	return &Inbox{mails: map[string]Mail{}, summaries: map[string]Summary{}, changed: make(chan struct{})}
}

// Changed returns a channel that is closed when the next event is stored. Call
// it before Mails, so that no change falls between the two.
func (in *Inbox) Changed() <-chan struct{} {
	in.mu.RLock()
	defer in.mu.RUnlock()
	return in.changed
}

// notify wakes everyone waiting on Changed. The caller holds the write lock.
func (in *Inbox) notify() {
	close(in.changed)
	in.changed = make(chan struct{})
}

// Apply updates the inbox with one event. Unknown event types are ignored.
// Applying the same event again leaves the inbox unchanged. Summaries are kept
// apart from mails, so a summary event may arrive before its mail and a mail
// collected again keeps its summary. A summary is not replaced by the news that
// summarizing started again.
func (in *Inbox) Apply(eventType string, value []byte) error {
	switch eventType {
	case events.MailCollectedType:
		var e events.MailCollected
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		return in.putMail(Mail{
			ID:          e.MailID,
			Subject:     deref(e.Subject),
			From:        deref(e.From),
			SentAt:      e.SentAt,
			Body:        e.Body,
			Attachments: e.Attachments.Count,
		})
	case events.MailSkippedType:
		var e events.MailSkipped
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		m := Mail{
			ID:         e.MailID,
			Subject:    deref(e.Subject),
			From:       deref(e.From),
			Skipped:    true,
			SkipReason: e.Reason,
		}
		if e.SentAt != nil {
			m.SentAt = *e.SentAt
		}
		return in.putMail(m)
	case events.SummarizationStartedType:
		var e events.SummarizationStarted
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		return in.putStarted(e.MailID)
	case events.MailSummarizedType:
		var e events.MailSummarized
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		return in.putSummary(e.MailID, Summary{
			State:          SummaryDone,
			Text:           e.Summary,
			Category:       e.Category,
			Urgency:        e.Urgency,
			ActionNeeded:   e.ActionNeeded,
			Phishing:       e.Phishing,
			AIInstructions: e.AIInstructions,
		})
	case events.SummarizationFailedType:
		var e events.SummarizationFailed
		if err := json.Unmarshal(value, &e); err != nil {
			return fmt.Errorf("decode %s: %w", eventType, err)
		}
		return in.putSummary(e.MailID, Summary{State: SummaryFailed})
	default:
		return nil
	}
}

func (in *Inbox) putMail(m Mail) error {
	if m.ID == "" {
		return errors.New("event has no mail id")
	}
	in.mu.Lock()
	defer in.mu.Unlock()
	in.mails[m.ID] = m
	in.notify()
	return nil
}

func (in *Inbox) putSummary(mailID string, s Summary) error {
	if mailID == "" {
		return errors.New("event has no mail id")
	}
	in.mu.Lock()
	defer in.mu.Unlock()
	in.summaries[mailID] = s
	in.notify()
	return nil
}

// putStarted marks a mail as being summarized, unless it already has a summary.
func (in *Inbox) putStarted(mailID string) error {
	if mailID == "" {
		return errors.New("event has no mail id")
	}
	in.mu.Lock()
	defer in.mu.Unlock()
	if in.summaries[mailID].State != SummaryDone {
		in.summaries[mailID] = Summary{State: SummaryRunning}
		in.notify()
	}
	return nil
}

// Mails returns every mail with its summary, newest first. Mails without a
// date come last. Ties are ordered by id, so the order is deterministic.
// A summary whose mail has not been seen is not listed.
func (in *Inbox) Mails() []Mail {
	in.mu.RLock()
	mails := make([]Mail, 0, len(in.mails))
	for id, m := range in.mails {
		m.Summary = in.summaries[id]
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
