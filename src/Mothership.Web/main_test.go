package main

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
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
