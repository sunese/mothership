package main

import (
	"bufio"
	"context"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"mothership/web/events"
	"mothership/web/inbox"
)

func TestEnabled(t *testing.T) {
	tests := map[string]bool{"": false, "false": false, "False": false, "true": true, "TRUE": true}
	for value, want := range tests {
		t.Setenv("Test__Enabled", value)
		got, err := enabled("Test__Enabled")
		if err != nil || got != want {
			t.Errorf("%q: got %v, %v; want %v", value, got, err, want)
		}
	}
}

func TestEnabledRejectsOtherValues(t *testing.T) {
	for _, value := range []string{"yes", "1", " true"} {
		t.Setenv("Test__Enabled", value)
		if _, err := enabled("Test__Enabled"); err == nil {
			t.Errorf("%q: want an error", value)
		}
	}
}

func TestEveryResponseHasTheContentSecurityPolicy(t *testing.T) {
	requests := map[string]*http.Request{
		"page":           httptest.NewRequest(http.MethodGet, "/", nil),
		"static file":    httptest.NewRequest(http.MethodGet, "/static/js/htmx.min.js", nil),
		"unknown path":   httptest.NewRequest(http.MethodGet, "/nothing", nil),
		"refused method": httptest.NewRequest(http.MethodPost, "/", nil),
	}
	for name, request := range requests {
		rec := httptest.NewRecorder()
		newHandler(nil).ServeHTTP(rec, request)

		policy := rec.Header().Get("Content-Security-Policy")
		if !strings.Contains(policy, "script-src 'self';") || strings.Contains(policy, "unsafe-") {
			t.Errorf("%s: Content-Security-Policy = %q", name, policy)
		}
		if got := rec.Header().Get("X-Content-Type-Options"); got != "nosniff" {
			t.Errorf("%s: X-Content-Type-Options = %q", name, got)
		}
	}
}

func TestOnlyGetAndHeadAreServed(t *testing.T) {
	for method, want := range map[string]int{
		http.MethodGet:    http.StatusOK,
		http.MethodHead:   http.StatusOK,
		http.MethodPost:   http.StatusMethodNotAllowed,
		http.MethodPut:    http.StatusMethodNotAllowed,
		http.MethodDelete: http.StatusMethodNotAllowed,
	} {
		rec := httptest.NewRecorder()
		newHandler(nil).ServeHTTP(rec, httptest.NewRequest(method, "/", nil))

		if rec.Code != want {
			t.Errorf("%s: status %d, want %d", method, rec.Code, want)
		}
	}
}

type readiness bool

func (r readiness) Ready() bool { return bool(r) }

// readMessage returns the event name and data of the next server-sent event,
// failing on any line that is neither.
func readMessage(t *testing.T, r *bufio.Reader) (event, data string) {
	t.Helper()
	var lines []string
	for {
		line, err := r.ReadString('\n')
		if err != nil {
			t.Fatal(err)
		}
		line = strings.TrimSuffix(line, "\n")
		if strings.ContainsRune(line, '\r') {
			t.Fatalf("carriage return in %q", line)
		}
		if line == "" {
			return event, strings.Join(lines, "\n")
		}
		if name, ok := strings.CutPrefix(line, "event: "); ok {
			event = name
		} else if text, ok := strings.CutPrefix(line, "data: "); ok {
			lines = append(lines, text)
		} else {
			t.Fatalf("unexpected line %q", line)
		}
	}
}

func apply(t *testing.T, in *inbox.Inbox, eventType, value string) {
	t.Helper()
	if err := in.Apply(eventType, []byte(value)); err != nil {
		t.Fatal(err)
	}
}

func TestStreamSendsTheListThenEachChange(t *testing.T) {
	in := inbox.New()
	// Mail text that tries to add fields of its own to the event stream.
	apply(t, in, events.MailCollectedType,
		`{"mailId":"mail-7-42","subject":"Invoice\revent: forged","body":"One\r\nTwo\r\rid: 1","sentAt":"2026-11-01T00:00:00Z"}`)
	server := httptest.NewServer(newHandler(&mailSource{inbox: in, feed: readiness(true)}))
	defer server.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
	defer cancel()
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, server.URL+"/mail/stream", nil)
	if err != nil {
		t.Fatal(err)
	}
	response, err := server.Client().Do(request)
	if err != nil {
		t.Fatal(err)
	}
	defer response.Body.Close()
	if got := response.Header.Get("Content-Type"); got != "text/event-stream" {
		t.Errorf("Content-Type = %q", got)
	}
	messages := bufio.NewReader(response.Body)
	expect := func(wants ...string) {
		t.Helper()
		event, data := readMessage(t, messages)
		if event != "mail" {
			t.Errorf("event = %q, want mail", event)
		}
		for _, want := range wants {
			if !strings.Contains(data, want) {
				t.Errorf("message does not contain %q: %q", want, data)
			}
		}
	}

	expect(`id="mail-list"`, `hx-swap-oob="true"`, "Invoice", "One\nTwo\n\nid: 1")

	apply(t, in, events.MailCollectedType, `{"mailId":"mail-7-43","subject":"Later","sentAt":"2026-11-02T00:00:00Z"}`)
	expect(`hx-swap-oob="beforebegin:#mail-mail-7-42"`, "Later")

	apply(t, in, events.MailSummarizedType, `{"mailId":"mail-7-42","summary":"<b>Pay</b> it."}`)
	expect(`id="summary-mail-7-42"`, "&lt;b&gt;Pay&lt;/b&gt; it.")
}

func TestStreamWaitsForTheReplay(t *testing.T) {
	handler := newHandler(&mailSource{inbox: inbox.New(), feed: readiness(false)})
	ctx, cancel := context.WithTimeout(context.Background(), 600*time.Millisecond)
	defer cancel()
	rec := httptest.NewRecorder()

	handler.ServeHTTP(rec, httptest.NewRequestWithContext(ctx, http.MethodGet, "/mail/stream", nil))

	if rec.Code != http.StatusOK || rec.Body.Len() != 0 {
		t.Errorf("status %d, body %q; want an open stream with nothing sent", rec.Code, rec.Body)
	}
}

func TestStreamAnswersHeadWithoutStreaming(t *testing.T) {
	handler := newHandler(&mailSource{inbox: inbox.New(), feed: readiness(true)})
	rec := httptest.NewRecorder()

	handler.ServeHTTP(rec, httptest.NewRequest(http.MethodHead, "/mail/stream", nil))

	if rec.Code != http.StatusOK || rec.Body.Len() != 0 {
		t.Errorf("status %d, body %q; want headers only", rec.Code, rec.Body)
	}
}

func TestHandlerWithMailOffServesPageWithoutMail(t *testing.T) {
	rec := httptest.NewRecorder()
	newHandler(nil).ServeHTTP(rec, httptest.NewRequest(http.MethodGet, "/", nil))

	if rec.Code != http.StatusOK {
		t.Fatalf("status %d, want 200", rec.Code)
	}
	if !strings.Contains(rec.Body.String(), "No sources are turned on") {
		t.Error("no-sources message not rendered")
	}
}
