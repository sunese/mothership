package views

import (
	"bytes"
	"context"
	"strings"
	"testing"
	"time"

	"mothership/web/inbox"
)

func renderHome(t *testing.T, mails []inbox.Mail, ready bool) string {
	t.Helper()
	var buf bytes.Buffer
	if err := Home(mails, ready).Render(context.Background(), &buf); err != nil {
		t.Fatal(err)
	}
	return buf.String()
}

func TestHomeEscapesMailFields(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{
		ID:      "proton-7-42",
		Subject: `<script>alert(1)</script>`,
		From:    `"><img src=x onerror=alert(1)>@example.com`,
		SentAt:  time.Date(2026, 11, 20, 7, 30, 0, 0, time.UTC),
	}}, true)

	for _, raw := range []string{"<script>alert", "<img"} {
		if strings.Contains(html, raw) {
			t.Errorf("rendered HTML contains %q", raw)
		}
	}
	for _, escaped := range []string{"&lt;script&gt;alert(1)&lt;/script&gt;", "&lt;img src=x onerror=alert(1)&gt;"} {
		if !strings.Contains(html, escaped) {
			t.Errorf("rendered HTML does not contain %q", escaped)
		}
	}
}

func TestHomeShowsLoadingUntilReady(t *testing.T) {
	mails := []inbox.Mail{{ID: "proton-7-42", Subject: "Invoice"}}

	if html := renderHome(t, mails, false); !strings.Contains(html, "Loading mail") || strings.Contains(html, "Invoice") {
		t.Error("not ready: want the loading message and no mail")
	}
	if html := renderHome(t, mails, true); !strings.Contains(html, "Invoice") {
		t.Error("ready: want the mail")
	}
}

func TestHomeShowsBodyBehindDetails(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "proton-7-42", Body: "Line one\nLine two"}}, true)

	if !strings.Contains(html, "<details") || !strings.Contains(html, "Show original") {
		t.Error("details element with Show original not found")
	}
	if !strings.Contains(html, "Line one\nLine two") {
		t.Error("body with its line break not found")
	}
}

func TestHomeHasNoDetailsWithoutBody(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "proton-7-43", Skipped: true}}, true)

	if strings.Contains(html, "<details") {
		t.Error("details element rendered for a mail without a body")
	}
}

func TestHomeEscapesBody(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{
		ID:   "proton-7-42",
		Body: `</div></details><script>alert(1)</script><a href="javascript:alert(2)" hx-get="/x">click</a>`,
	}}, true)

	for _, raw := range []string{"<script>alert", "<a href", `hx-get="/x"`} {
		if strings.Contains(html, raw) {
			t.Errorf("rendered HTML contains %q", raw)
		}
	}
	if strings.Count(html, "</details>") != 1 {
		t.Error("body closed the details element")
	}
}

func TestHomeShowsAttachmentCount(t *testing.T) {
	tests := map[int]string{0: "", 1: "1 attachment", 2: "2 attachments"}
	for count, want := range tests {
		html := renderHome(t, []inbox.Mail{{ID: "proton-7-42", Attachments: count}}, true)

		if want == "" && strings.Contains(html, "attachment") {
			t.Errorf("%d attachments: want no label", count)
		}
		if want != "" && !strings.Contains(html, ">"+want+"<") {
			t.Errorf("%d attachments: label %q not found", count, want)
		}
	}
}

func TestHomeShowsSkippedReason(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "proton-7-43", Skipped: true, SkipReason: "TooLarge"}}, true)

	if !strings.Contains(html, "Not downloaded: too large") {
		t.Error("skip reason not found")
	}
}
