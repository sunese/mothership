package events

import (
	"encoding/json"
	"os"
	"path/filepath"
	"reflect"
	"sort"
	"testing"
	"time"
)

func readSample(t *testing.T, name string) []byte {
	t.Helper()
	b, err := os.ReadFile(filepath.Join("..", "..", "..", "contracts", "samples", name))
	if err != nil {
		t.Fatal(err)
	}
	return b
}

// fieldNames returns the dotted path of every object key in a JSON document.
// Array elements share the path of their array.
func fieldNames(t *testing.T, b []byte) []string {
	t.Helper()
	var v any
	if err := json.Unmarshal(b, &v); err != nil {
		t.Fatal(err)
	}
	set := map[string]bool{}
	var walk func(prefix string, v any)
	walk = func(prefix string, v any) {
		switch v := v.(type) {
		case map[string]any:
			for k, child := range v {
				set[prefix+k] = true
				walk(prefix+k+".", child)
			}
		case []any:
			for _, child := range v {
				walk(prefix, child)
			}
		}
	}
	walk("", v)
	names := make([]string, 0, len(set))
	for n := range set {
		names = append(names, n)
	}
	sort.Strings(names)
	return names
}

// assertSameFieldNames decodes the sample into v, encodes v again and expects
// the same field names. encoding/json matches names case-insensitively and
// ignores missing fields when decoding, so decoding alone would not catch a
// misspelled or missing struct tag.
func assertSameFieldNames(t *testing.T, sample []byte, v any) {
	t.Helper()
	if err := json.Unmarshal(sample, v); err != nil {
		t.Fatal(err)
	}
	encoded, err := json.Marshal(v)
	if err != nil {
		t.Fatal(err)
	}
	want, got := fieldNames(t, sample), fieldNames(t, encoded)
	if !reflect.DeepEqual(want, got) {
		t.Errorf("field names differ\nsample: %v\nstruct: %v", want, got)
	}
}

func withUnknownField(t *testing.T, sample []byte) []byte {
	t.Helper()
	var m map[string]any
	if err := json.Unmarshal(sample, &m); err != nil {
		t.Fatal(err)
	}
	m["addedInALaterVersion"] = "ignored"
	b, err := json.Marshal(m)
	if err != nil {
		t.Fatal(err)
	}
	return b
}

func TestMailCollectedSampleHasSameFieldNames(t *testing.T) {
	assertSameFieldNames(t, readSample(t, "MailCollected.v1.json"), &MailCollected{})
}

func TestMailSkippedSampleHasSameFieldNames(t *testing.T) {
	assertSameFieldNames(t, readSample(t, "MailSkipped.v1.json"), &MailSkipped{})
}

func TestMailSummarizedSampleHasSameFieldNames(t *testing.T) {
	assertSameFieldNames(t, readSample(t, "MailSummarized.v1.json"), &MailSummarized{})
}

func TestSummarizationStartedSampleHasSameFieldNames(t *testing.T) {
	assertSameFieldNames(t, readSample(t, "SummarizationStarted.v1.json"), &SummarizationStarted{})
}

func TestSummarizationStartedSampleDecodes(t *testing.T) {
	var e SummarizationStarted
	if err := json.Unmarshal(withUnknownField(t, readSample(t, "SummarizationStarted.v1.json")), &e); err != nil {
		t.Fatal(err)
	}

	if e.MailID != "mail-7-42" || e.EventID != "mail-7-42.summarization-started" {
		t.Errorf("ids = %q, %q", e.MailID, e.EventID)
	}
}

func TestSummarizationFailedSampleHasSameFieldNames(t *testing.T) {
	assertSameFieldNames(t, readSample(t, "SummarizationFailed.v1.json"), &SummarizationFailed{})
}

func TestMailSummarizedSampleDecodes(t *testing.T) {
	var e MailSummarized
	if err := json.Unmarshal(withUnknownField(t, readSample(t, "MailSummarized.v1.json")), &e); err != nil {
		t.Fatal(err)
	}

	if e.MailID != "mail-7-42" || e.CausationID != "mail-7-42.collected" {
		t.Errorf("mailId = %q, causationId = %q", e.MailID, e.CausationID)
	}
	if e.Category != "finance" || e.Urgency != "normal" || !e.ActionNeeded || e.Phishing || e.AIInstructions {
		t.Errorf("decision = %q, %q, %v, %v, %v", e.Category, e.Urgency, e.ActionNeeded, e.Phishing, e.AIInstructions)
	}
	if e.Scores.UrgencyScore != 1.13 || e.Model != "qwen3.5:9b" || e.DecisionModel != "pplx-decider-flash" {
		t.Errorf("scores and models = %+v, %q, %q", e.Scores, e.Model, e.DecisionModel)
	}
}

func TestSummarizationFailedSampleDecodes(t *testing.T) {
	var e SummarizationFailed
	if err := json.Unmarshal(withUnknownField(t, readSample(t, "SummarizationFailed.v1.json")), &e); err != nil {
		t.Fatal(err)
	}

	if e.MailID != "mail-7-43" || e.Reason != "ModelUnavailable" || e.Attempts != 3 {
		t.Errorf("mailId = %q, reason = %q, attempts = %d", e.MailID, e.Reason, e.Attempts)
	}
}

func TestMailCollectedSampleDecodes(t *testing.T) {
	var e MailCollected
	if err := json.Unmarshal(withUnknownField(t, readSample(t, "MailCollected.v1.json")), &e); err != nil {
		t.Fatal(err)
	}

	if e.MailID != "mail-7-42" || e.EventID != "mail-7-42.collected" {
		t.Errorf("ids = %q, %q", e.MailID, e.EventID)
	}
	if e.Subject == nil || *e.Subject != "Invoice for November" {
		t.Errorf("subject = %v", e.Subject)
	}
	wantSent := time.Date(2026, 11, 20, 7, 30, 0, 0, time.UTC)
	if !e.SentAt.Equal(wantSent) {
		t.Errorf("sentAt = %v, want %v", e.SentAt, wantSent)
	}
	if e.Attachments.Count != 2 || len(e.Attachments.Items) != 2 {
		t.Fatalf("attachments = %+v", e.Attachments)
	}
	if second := e.Attachments.Items[1]; second.FileName != nil || second.SizeBytes != nil {
		t.Errorf("second attachment = %+v, want null file name and size", second)
	}
}

func TestMailSkippedSampleDecodes(t *testing.T) {
	var e MailSkipped
	if err := json.Unmarshal(withUnknownField(t, readSample(t, "MailSkipped.v1.json")), &e); err != nil {
		t.Fatal(err)
	}

	if e.MailID != "mail-7-43" || e.Reason != SkipTooLarge {
		t.Errorf("mailId = %q, reason = %q", e.MailID, e.Reason)
	}
	if e.Subject != nil || e.SentAt != nil {
		t.Errorf("subject = %v, sentAt = %v, want both null", e.Subject, e.SentAt)
	}
	if e.SizeBytes == nil || *e.SizeBytes != 30_000_000 || e.MaxBytes != 25_000_000 {
		t.Errorf("sizeBytes = %v, maxBytes = %d", e.SizeBytes, e.MaxBytes)
	}
}
