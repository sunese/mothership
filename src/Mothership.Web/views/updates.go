package views

import (
	"mothership/web/inbox"

	"github.com/a-h/templ"
)

// Sent is what one open page holds: each mail as it was last sent to it.
type Sent map[string]inbox.Mail

// Snapshot returns the whole mail list, which replaces whatever the page holds,
// and what the page holds afterwards.
func Snapshot(mails []inbox.Mail) (templ.Component, Sent) {
	sent := Sent{}
	for _, m := range mails {
		sent[m.ID] = m
	}
	return mailList(MailSection{Mails: mails, Ready: true}, true), sent
}

// Updates returns the htmx out-of-band swaps that bring a page holding sent up
// to date with mails, which are newest first. It records them in sent.
func Updates(sent Sent, mails []inbox.Mail) []templ.Component {
	var updates []templ.Component
	// older is the row id of the closest older mail on the page. Walking from
	// the oldest mail, a new one is inserted before it.
	older := ""
	for i := len(mails) - 1; i >= 0; i-- {
		m := mails[i]
		previous, onPage := sent[m.ID]
		sent[m.ID] = m
		id, ok := rowID(m)

		switch {
		case !onPage:
			// The list shows the newest first, so the oldest mail goes last.
			position := "beforeend:#" + mailListID
			if older != "" {
				position = "beforebegin:#" + older
			}
			updates = append(updates, insertedRow(m, position))
		case previous == m || !ok:
			// Unchanged, or a row without an id that cannot be replaced.
		case withoutSummary(previous) == withoutSummary(m):
			updates = append(updates, mailSummary(m, true))
		default:
			updates = append(updates, mailRow(m, true))
		}

		if ok {
			older = id
		}
	}
	return updates
}

func withoutSummary(m inbox.Mail) inbox.Mail {
	m.Summary = inbox.Summary{}
	return m
}
