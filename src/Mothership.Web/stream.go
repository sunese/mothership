package main

import (
	"bytes"
	"context"
	"fmt"
	"io"
	"log"
	"net/http"
	"strings"
	"time"

	"mothership/web/views"

	"github.com/a-h/templ"
)

// minInterval is the shortest time between two messages to one page. Changes in
// between are sent together, so a long run of events does not flood the page.
const minInterval = 250 * time.Millisecond

// stream sends a page the mail list and then each change to it, as server-sent
// events, until the page goes away. Every connection starts with the whole
// list, so a page that reconnects misses nothing and needs no resume position.
// https://html.spec.whatwg.org/multipage/server-sent-events.html
func (s *mailSource) stream(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Content-Type", "text/event-stream")
	w.Header().Set("Cache-Control", "no-store")
	if r.Method == http.MethodHead {
		return
	}
	response := http.NewResponseController(w)
	if err := response.Flush(); err != nil {
		log.Printf("stream: %v", err)
		return
	}

	ctx := r.Context()
	// The model is partial until the replay has caught up.
	for !s.feed.Ready() {
		if !wait(ctx, minInterval) {
			return
		}
	}

	changed := s.inbox.Changed()
	snapshot, sent := views.Snapshot(s.inbox.Mails())
	updates := []templ.Component{snapshot}
	for {
		if len(updates) > 0 {
			if err := writeMessage(ctx, w, updates); err != nil {
				return
			}
			if err := response.Flush(); err != nil {
				return
			}
			if !wait(ctx, minInterval) {
				return
			}
		}
		select {
		case <-ctx.Done():
			return
		case <-changed:
		}
		changed = s.inbox.Changed()
		updates = views.Updates(sent, s.inbox.Mails())
	}
}

// wait pauses for d. It returns false if ctx is done first.
func wait(ctx context.Context, d time.Duration) bool {
	select {
	case <-ctx.Done():
		return false
	case <-time.After(d):
		return true
	}
}

// writeMessage renders the components into one "mail" event. Each line is its
// own data field. A carriage return also ends a line in the event stream
// format, so it is turned into a newline first: mail text cannot end the field
// and start one of its own.
func writeMessage(ctx context.Context, w io.Writer, components []templ.Component) error {
	var html bytes.Buffer
	for _, c := range components {
		if err := c.Render(ctx, &html); err != nil {
			log.Print(err)
			return err
		}
	}
	text := strings.ReplaceAll(html.String(), "\r\n", "\n")
	text = strings.ReplaceAll(text, "\r", "\n")
	_, err := fmt.Fprintf(w, "event: mail\ndata: %s\n\n", strings.ReplaceAll(text, "\n", "\ndata: "))
	return err
}
