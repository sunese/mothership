package inbox

import (
	"os"
	"path/filepath"
	"reflect"
	"testing"
	"time"

	"mothership/web/events"
)

func readSample(t *testing.T, name string) []byte {
	t.Helper()
	b, err := os.ReadFile(filepath.Join("..", "..", "..", "contracts", "samples", name))
	if err != nil {
		t.Fatal(err)
	}
	return b
}

func mustApply(t *testing.T, in *Inbox, eventType string, value []byte) {
	t.Helper()
	if err := in.Apply(eventType, value); err != nil {
		t.Fatal(err)
	}
}

func TestApplyCollected(t *testing.T) {
	in := New()
	mustApply(t, in, events.MailCollectedType, readSample(t, "MailCollected.v1.json"))

	want := []Mail{{
		ID:          "proton-7-42",
		Subject:     "Invoice for November",
		From:        "billing@example.com",
		SentAt:      time.Date(2026, 11, 20, 7, 30, 0, 0, time.UTC),
		Body:        "Your invoice for November is attached. Amount due: 42.00 EUR.",
		Attachments: 2,
	}}
	got := in.Mails()
	if len(got) != 1 || !got[0].SentAt.Equal(want[0].SentAt) {
		t.Fatalf("Mails() = %+v, want %+v", got, want)
	}
	got[0].SentAt = want[0].SentAt
	if !reflect.DeepEqual(got, want) {
		t.Errorf("Mails() = %+v, want %+v", got, want)
	}
}

func TestApplySkipped(t *testing.T) {
	in := New()
	mustApply(t, in, events.MailSkippedType, readSample(t, "MailSkipped.v1.json"))

	want := []Mail{{
		ID:         "proton-7-43",
		From:       "friend@example.com",
		Skipped:    true,
		SkipReason: events.SkipTooLarge,
	}}
	if got := in.Mails(); !reflect.DeepEqual(got, want) {
		t.Errorf("Mails() = %+v, want %+v", got, want)
	}
}

func TestApplyIgnoresUnknownEventType(t *testing.T) {
	in := New()
	mustApply(t, in, "MailSummarized", []byte(`{"mailId":"proton-7-42"}`))

	if got := in.Mails(); len(got) != 0 {
		t.Errorf("Mails() = %+v, want none", got)
	}
}

func TestApplyTwiceGivesOneMail(t *testing.T) {
	in := New()
	sample := readSample(t, "MailCollected.v1.json")
	mustApply(t, in, events.MailCollectedType, sample)
	mustApply(t, in, events.MailCollectedType, sample)

	if got := in.Mails(); len(got) != 1 {
		t.Errorf("Mails() has %d mails, want 1", len(got))
	}
}

func TestApplyRejectsMalformedEvents(t *testing.T) {
	tests := map[string]string{
		"invalid JSON":    `{"mailId":`,
		"wrong type":      `{"mailId":42}`,
		"missing mail id": `{"subject":"Hello"}`,
	}
	for name, value := range tests {
		t.Run(name, func(t *testing.T) {
			in := New()
			if err := in.Apply(events.MailCollectedType, []byte(value)); err == nil {
				t.Error("Apply returned nil, want an error")
			}
			if got := in.Mails(); len(got) != 0 {
				t.Errorf("Mails() = %+v, want none", got)
			}
		})
	}
}

func TestMailsAreNewestFirstWithUndatedLast(t *testing.T) {
	in := New()
	mustApply(t, in, events.MailSkippedType, []byte(`{"mailId":"undated"}`))
	mustApply(t, in, events.MailCollectedType, []byte(`{"mailId":"older","sentAt":"2026-11-01T00:00:00+00:00"}`))
	mustApply(t, in, events.MailCollectedType, []byte(`{"mailId":"newer-b","sentAt":"2026-11-02T00:00:00+00:00"}`))
	mustApply(t, in, events.MailCollectedType, []byte(`{"mailId":"newer-a","sentAt":"2026-11-02T00:00:00+00:00"}`))

	var ids []string
	for _, m := range in.Mails() {
		ids = append(ids, m.ID)
	}
	want := []string{"newer-a", "newer-b", "older", "undated"}
	if !reflect.DeepEqual(ids, want) {
		t.Errorf("order = %v, want %v", ids, want)
	}
}

func TestReplayGivesIdenticalModel(t *testing.T) {
	log := []struct {
		eventType string
		value     []byte
	}{
		{events.MailCollectedType, readSample(t, "MailCollected.v1.json")},
		{events.MailSkippedType, readSample(t, "MailSkipped.v1.json")},
		{"MailSummarized", []byte(`{}`)},
	}

	replay := func() []Mail {
		in := New()
		for _, e := range log {
			mustApply(t, in, e.eventType, e.value)
		}
		return in.Mails()
	}

	if first, second := replay(), replay(); !reflect.DeepEqual(first, second) {
		t.Errorf("replays differ:\n%+v\n%+v", first, second)
	}
}
