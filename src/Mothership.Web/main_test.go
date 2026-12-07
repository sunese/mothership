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
