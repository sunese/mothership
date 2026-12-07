package main

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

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

func TestSummaryFragment(t *testing.T) {
	in := inbox.New()
	for eventType, value := range map[string]string{
		events.MailCollectedType:  `{"mailId":"mail-7-42","subject":"Invoice","body":"Original text"}`,
		events.MailSummarizedType: `{"mailId":"mail-7-42","summary":"<b>Pay</b> the invoice."}`,
		events.MailSkippedType:    `{"mailId":"mail-7-43"}`,
	} {
		if err := in.Apply(eventType, []byte(value)); err != nil {
			t.Fatal(err)
		}
	}
	get := func(ready bool, path string) *httptest.ResponseRecorder {
		rec := httptest.NewRecorder()
		handler := newHandler(&mailSource{inbox: in, feed: readiness(ready)})
		handler.ServeHTTP(rec, httptest.NewRequest(http.MethodGet, path, nil))
		return rec
	}

	rec := get(true, "/mail/mail-7-42/summary")
	body := rec.Body.String()
	if rec.Code != http.StatusOK || !strings.Contains(body, "&lt;b&gt;Pay&lt;/b&gt; the invoice.") {
		t.Errorf("status %d, body %q; want the escaped summary", rec.Code, body)
	}
	for _, unwanted := range []string{"<html", "Invoice", "Original text", "hx-"} {
		if strings.Contains(body, unwanted) {
			t.Errorf("fragment contains %q", unwanted)
		}
	}

	for path, want := range map[string]int{
		"/mail/mail-7-43/summary": http.StatusNotFound,
		"/mail/mail-7-99/summary": http.StatusNotFound,
	} {
		if got := get(true, path).Code; got != want {
			t.Errorf("%s: status %d, want %d", path, got, want)
		}
	}
	if got := get(false, "/mail/mail-7-42/summary").Code; got != http.StatusServiceUnavailable {
		t.Errorf("while replaying: status %d, want 503", got)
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
