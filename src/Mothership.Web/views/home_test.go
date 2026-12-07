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
	if err := Home(&MailSection{Mails: mails, Ready: ready}).Render(context.Background(), &buf); err != nil {
		t.Fatal(err)
	}
	return buf.String()
}

func TestHomeWithMailOffShowsNoMailSection(t *testing.T) {
	var buf bytes.Buffer
	if err := Home(nil).Render(context.Background(), &buf); err != nil {
		t.Fatal(err)
	}
	html := buf.String()

	if strings.Contains(html, ">Mail<") {
		t.Error("mail section rendered while mail is off")
	}
	if !strings.Contains(html, "No sources are turned on") {
		t.Error("no-sources message not rendered")
	}
}

func TestHomeWithMailOnHidesNoSourcesMessage(t *testing.T) {
	if html := renderHome(t, nil, true); strings.Contains(html, "No sources are turned on") {
		t.Error("no-sources message rendered while mail is on")
	}
}

func TestHomeEscapesMailFields(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{
		ID:      "mail-7-42",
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
	mails := []inbox.Mail{{ID: "mail-7-42", Subject: "Invoice"}}

	if html := renderHome(t, mails, false); !strings.Contains(html, "Loading mail") || strings.Contains(html, "Invoice") {
		t.Error("not ready: want the loading message and no mail")
	}
	if html := renderHome(t, mails, true); !strings.Contains(html, "Invoice") {
		t.Error("ready: want the mail")
	}
}

func TestHomeShowsBodyBehindDetails(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-42", Body: "Line one\nLine two"}}, true)

	if !strings.Contains(html, "<details") || !strings.Contains(html, "Show original") {
		t.Error("details element with Show original not found")
	}
	if !strings.Contains(html, "Line one\nLine two") {
		t.Error("body with its line break not found")
	}
}

func TestHomeHasNoDetailsWithoutBody(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-43", Skipped: true}}, true)

	if strings.Contains(html, "<details") {
		t.Error("details element rendered for a mail without a body")
	}
}

func TestHomeEscapesBody(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{
		ID:   "mail-7-42",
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
		html := renderHome(t, []inbox.Mail{{ID: "mail-7-42", Attachments: count}}, true)

		if want == "" && strings.Contains(html, "attachment") {
			t.Errorf("%d attachments: want no label", count)
		}
		if want != "" && !strings.Contains(html, ">"+want+"<") {
			t.Errorf("%d attachments: label %q not found", count, want)
		}
	}
}

func TestHomeShowsSummaryAndTags(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-42", Summary: inbox.Summary{
		State:        inbox.SummaryDone,
		Text:         "Nordic Power sent the October invoice.",
		Category:     "finance",
		Urgency:      "high",
		ActionNeeded: true,
	}}}, true)

	for _, want := range []string{"Nordic Power sent the October invoice.", ">Finance<", ">Urgent<", ">Action needed<"} {
		if !strings.Contains(html, want) {
			t.Errorf("rendered HTML does not contain %q", want)
		}
	}
}

func TestHomeHidesSummaryOfFlaggedMail(t *testing.T) {
	tests := map[string]inbox.Summary{
		"phishing":        {State: inbox.SummaryDone, Text: "Bank account locked", Phishing: true},
		"ai instructions": {State: inbox.SummaryDone, Text: "Bank account locked", AIInstructions: true},
	}
	for name, s := range tests {
		t.Run(name, func(t *testing.T) {
			html := renderHome(t, []inbox.Mail{{ID: "mail-7-6", Summary: s}}, true)

			if strings.Contains(html, "Bank account locked") {
				t.Error("summary of a flagged mail was rendered")
			}
			if !strings.Contains(html, "The summary is hidden") || !strings.Contains(html, warningTitle(s)) {
				t.Error("warning not rendered")
			}
		})
	}
}

func TestHomeShowsPendingAndFailedSummaries(t *testing.T) {
	html := renderHome(t, []inbox.Mail{
		{ID: "a", Summary: inbox.Summary{State: inbox.SummaryPending}},
		{ID: "b", Summary: inbox.Summary{State: inbox.SummaryFailed}},
	}, true)

	if !strings.Contains(html, "Queued for summary") || !strings.Contains(html, "Summary failed") {
		t.Error("pending or failed state not rendered")
	}
}

func TestHomeConnectsToTheStream(t *testing.T) {
	for _, ready := range []bool{false, true} {
		html := renderHome(t, nil, ready)

		for _, want := range []string{`sse-connect="/mail/stream"`, `id="mail-list"`, "htmx-ext-sse.min.js"} {
			if !strings.Contains(html, want) {
				t.Errorf("ready %v: rendered HTML does not contain %q", ready, want)
			}
		}
	}
}

func TestHomeGivesRowsIDsForUpdates(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-42", Body: "Text"}}, true)

	for _, want := range []string{`id="mail-mail-7-42"`, `id="summary-mail-7-42"`, `id="original-mail-7-42" hx-preserve="true"`} {
		if !strings.Contains(html, want) {
			t.Errorf("rendered HTML does not contain %q", want)
		}
	}
	if strings.Contains(html, "hx-swap-oob") {
		t.Error("the page itself has out-of-band swaps")
	}
}

func renderUpdates(t *testing.T, sent Sent, mails []inbox.Mail) []string {
	t.Helper()
	var rendered []string
	for _, u := range Updates(sent, mails) {
		var buf bytes.Buffer
		if err := u.Render(context.Background(), &buf); err != nil {
			t.Fatal(err)
		}
		rendered = append(rendered, buf.String())
	}
	return rendered
}

func TestNewMailsAreInsertedInOrder(t *testing.T) {
	onPage := inbox.Mail{ID: "mail-7-2", Subject: "Middle"}
	_, sent := Snapshot([]inbox.Mail{onPage})

	got := renderUpdates(t, sent, []inbox.Mail{
		{ID: "mail-7-4", Subject: "Newest"},
		{ID: "mail-7-3", Subject: "Newer"},
		onPage,
		{ID: "mail-7-1", Subject: "Oldest"},
	})

	// Each insert refers to a row that is on the page by the time it is applied.
	want := []struct{ subject, position string }{
		{"Oldest", `hx-swap-oob="beforeend:#mail-list"`},
		{"Newer", `hx-swap-oob="beforebegin:#mail-mail-7-2"`},
		{"Newest", `hx-swap-oob="beforebegin:#mail-mail-7-3"`},
	}
	if len(got) != len(want) {
		t.Fatalf("%d updates, want %d: %q", len(got), len(want), got)
	}
	for i, w := range want {
		if !strings.Contains(got[i], w.subject) || !strings.Contains(got[i], w.position) {
			t.Errorf("update %d = %q, want %s at %s", i, got[i], w.subject, w.position)
		}
	}
}

func TestChangedSummaryReplacesOnlyTheSummary(t *testing.T) {
	m := inbox.Mail{ID: "mail-7-42", Subject: "Invoice", Body: "Original text"}
	_, sent := Snapshot([]inbox.Mail{m})
	m.Summary = inbox.Summary{State: inbox.SummaryRunning}

	got := renderUpdates(t, sent, []inbox.Mail{m})

	if len(got) != 1 || !strings.Contains(got[0], `id="summary-mail-7-42" hx-swap-oob="true"`) || !strings.Contains(got[0], "Summarizing") {
		t.Fatalf("updates = %q, want the summary", got)
	}
	if strings.Contains(got[0], "Invoice") || strings.Contains(got[0], "Original text") {
		t.Error("more than the summary was sent")
	}
	if again := renderUpdates(t, sent, []inbox.Mail{m}); len(again) != 0 {
		t.Errorf("unchanged mail was sent again: %q", again)
	}
}

func TestMailCollectedAgainDifferentlyReplacesItsRow(t *testing.T) {
	m := inbox.Mail{ID: "mail-7-42", Subject: "Invoice"}
	_, sent := Snapshot([]inbox.Mail{m})
	m.Subject = "Corrected invoice"

	got := renderUpdates(t, sent, []inbox.Mail{m})

	if len(got) != 1 || !strings.Contains(got[0], `id="mail-mail-7-42" hx-swap-oob="true"`) {
		t.Errorf("updates = %q, want the row", got)
	}
}

func TestHomeShowsSpinnerWhileSummarizing(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-42", Summary: inbox.Summary{State: inbox.SummaryRunning}}}, true)

	if !strings.Contains(html, "animate-spin") || !strings.Contains(html, "Summarizing") {
		t.Error("spinner not rendered")
	}
}

func TestUnexpectedIDsStayOutOfAttributes(t *testing.T) {
	for _, id := range []string{"", "mail", "../../x", "mail-7-42?a=b", `mail-7-42" hx-on="x`, "Mail-7-42"} {
		html := renderHome(t, []inbox.Mail{{ID: id, Body: "Text"}}, true)

		if strings.Contains(html, "hx-preserve") || strings.Contains(html, `id="mail-mail`) || strings.Contains(html, "summary-") {
			t.Errorf("%q: used in an attribute", id)
		}

		// The mail is still inserted, but nothing refers to it by id.
		_, sent := Snapshot(nil)
		got := renderUpdates(t, sent, []inbox.Mail{{ID: "mail-7-2"}, {ID: id}})
		if len(got) != 2 || !strings.Contains(got[1], `hx-swap-oob="beforeend:#mail-list"`) {
			t.Errorf("%q: updates = %q", id, got)
		}
	}
}

func TestHomeShowsNoSummaryStateForSkippedMail(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-43", Skipped: true, SkipReason: "TooLarge"}}, true)

	if strings.Contains(html, "Queued for summary") || strings.Contains(html, "summary-mail-7-43") {
		t.Error("skipped mail shown as waiting for a summary")
	}
}

func TestHomeEscapesSummary(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "a", Summary: inbox.Summary{
		State:    inbox.SummaryDone,
		Text:     `<script>alert(1)</script>`,
		Category: `<img src=x onerror=alert(1)>`,
	}}}, true)

	if strings.Contains(html, "<script>alert") || strings.Contains(html, "<img") {
		t.Error("summary or category rendered as markup")
	}
	if !strings.Contains(html, "&lt;script&gt;alert(1)&lt;/script&gt;") {
		t.Error("escaped summary not found")
	}
	if !strings.Contains(html, ">Other<") {
		t.Error("unknown category not shown as Other")
	}
}

func TestHomeConfiguresHtmxWithoutEval(t *testing.T) {
	html := renderHome(t, nil, true)

	for _, want := range []string{
		`name="htmx-config"`,
		"&#34;allowEval&#34;:false",
		"&#34;allowScriptTags&#34;:false",
		"&#34;includeIndicatorStyles&#34;:false",
	} {
		if !strings.Contains(html, want) {
			t.Errorf("rendered HTML does not contain %q", want)
		}
	}
}

func TestHomeShowsSkippedReason(t *testing.T) {
	html := renderHome(t, []inbox.Mail{{ID: "mail-7-43", Skipped: true, SkipReason: "TooLarge"}}, true)

	if !strings.Contains(html, "Not downloaded: too large") {
		t.Error("skip reason not found")
	}
}
