package views

import (
	"fmt"
	"mothership/web/events"
	"mothership/web/inbox"
	"regexp"
)

// mailIDPattern is the form of the collector's mail ids: account label,
// UIDVALIDITY and UID. None of the parts comes from mail content.
var mailIDPattern = regexp.MustCompile(`^[a-z0-9]+-[0-9]+-[0-9]+$`)

const mailListID = "mail-list"

// rowID is the element id of a mail's row. It is not ok when the mail id is not
// of the expected form: it then goes into no attribute, and the row is not
// updated while the page is open.
func rowID(m inbox.Mail) (string, bool) {
	return elementID("mail-", m)
}

func summaryID(m inbox.Mail) (string, bool) {
	return elementID("summary-", m)
}

func originalID(m inbox.Mail) (string, bool) {
	return elementID("original-", m)
}

func elementID(prefix string, m inbox.Mail) (string, bool) {
	if !mailIDPattern.MatchString(m.ID) {
		return "", false
	}
	return prefix + m.ID, true
}

// MailSection is what the page shows of mail.
type MailSection struct {
	Mails []inbox.Mail
	// Ready reports whether the replay of the event log has caught up.
	Ready bool
}

func subjectText(m inbox.Mail) string {
	if m.Subject == "" {
		return "(no subject)"
	}
	return m.Subject
}

func fromText(m inbox.Mail) string {
	if m.From == "" {
		return "(unknown sender)"
	}
	return m.From
}

func sentText(m inbox.Mail) string {
	if m.SentAt.IsZero() {
		return "no date"
	}
	return m.SentAt.Local().Format("2 Jan 2006 15:04")
}

func attachmentsText(m inbox.Mail) string {
	if m.Attachments <= 0 {
		return "no attachments"
	}

	if m.Attachments == 1 {
		return "1 attachment"
	}

	return fmt.Sprintf("%d attachments", m.Attachments)

}

var categoryNames = map[string]string{
	"personal":     "Personal",
	"work":         "Work",
	"finance":      "Finance",
	"health":       "Health",
	"shopping":     "Shopping",
	"travel":       "Travel",
	"newsletter":   "Newsletter",
	"notification": "Notification",
	"other":        "Other",
}

// categoryText names a category. A value this version does not know is shown
// as "Other", since categories may be added later.
func categoryText(category string) string {
	if name, ok := categoryNames[category]; ok {
		return name
	}
	return "Other"
}

func warningTitle(s inbox.Summary) string {
	switch {
	case s.Phishing && s.AIInstructions:
		return "Possible phishing, with instructions aimed at an AI"
	case s.Phishing:
		return "Possible phishing"
	default:
		return "Contains instructions aimed at an AI"
	}
}

func skipText(m inbox.Mail) string {
	switch m.SkipReason {
	case events.SkipTooLarge:
		return "Not downloaded: too large"
	case events.SkipSizeUnknown:
		return "Not downloaded: size unknown"
	default:
		return "Not downloaded"
	}
}
