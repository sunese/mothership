package main

import (
	"context"
	"embed"
	"fmt"
	"io/fs"
	"log"
	"net/http"
	"os"
	"strconv"
	"strings"

	"mothership/web/events"
	"mothership/web/feed"
	"mothership/web/inbox"
	"mothership/web/views"

	"github.com/a-h/templ"
	"github.com/twmb/franz-go/pkg/kgo"
)

//go:embed static
var embedded embed.FS

// contentSecurityPolicy allows only the page's own scripts, styles, images and
// requests. Without 'unsafe-inline' and 'unsafe-eval', markup that slipped
// through escaping cannot run script.
// https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Content-Security-Policy
const contentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; " +
	"img-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"

// mailSource is the mail read model and the feed that fills it.
type mailSource struct {
	inbox *inbox.Inbox
	feed  interface{ Ready() bool }
}

func main() {
	addr := env("ADDR", "localhost:8080")
	mailOn, err := enabled("Mail__Enabled")
	if err != nil {
		log.Fatal(err)
	}

	var mail *mailSource
	if mailOn {
		mail = startMail(context.Background())
	} else {
		log.Print("mail is off: Mail__Enabled is not true")
	}

	log.Printf("listening on http://%s", addr)
	log.Fatal(http.ListenAndServe(addr, newHandler(mail)))
}

// startMail replays mail.events into a new Inbox and keeps following it.
func startMail(ctx context.Context) *mailSource {
	brokers := os.Getenv("ConnectionStrings__kafka")
	if brokers == "" {
		log.Fatal("ConnectionStrings__kafka is not set")
	}

	// No consumer group: the read model lives in memory, so every start
	// replays the topic from the earliest offset.
	client, err := kgo.NewClient(
		kgo.SeedBrokers(strings.Split(brokers, ",")...),
		kgo.ConsumeTopics(events.Topic),
	)
	if err != nil {
		log.Fatal(err)
	}

	in := inbox.New()
	mailFeed, err := feed.New(ctx, client, in)
	if err != nil {
		log.Fatal(err)
	}
	go func() {
		log.Fatal(mailFeed.Run(ctx))
	}()
	return &mailSource{inbox: in, feed: mailFeed}
}

// newHandler serves the page. mail is nil when mail is off.
func newHandler(mail *mailSource) http.Handler {
	mux := http.NewServeMux()

	// DEV serves assets from disk so CSS changes show up without a rebuild.
	var assets fs.FS = embedded
	if os.Getenv("DEV") != "" {
		assets = os.DirFS(".")
	}
	static := http.FileServerFS(assets)
	if os.Getenv("DEV") != "" {
		static = noStore(static)
	}
	mux.Handle("GET /static/", static)

	mux.HandleFunc("GET /{$}", func(w http.ResponseWriter, r *http.Request) {
		var mailSection *views.MailSection
		if mail != nil {
			mailSection = &views.MailSection{Mails: mail.inbox.Mails(), Ready: mail.feed.Ready()}
		}
		render(w, r, views.Home(mailSection))
	})

	if mail != nil {
		mux.HandleFunc("GET /mail/{id}/summary", mail.summary)
	}

	return secured(mux)
}

// summary serves one mail's summary fragment, which the page polls. htmx leaves
// the page as it is on an error status and asks again.
func (s *mailSource) summary(w http.ResponseWriter, r *http.Request) {
	if !s.feed.Ready() {
		http.Error(w, "loading mail", http.StatusServiceUnavailable)
		return
	}
	m, ok := s.inbox.Mail(r.PathValue("id"))
	if !ok || m.Skipped {
		http.NotFound(w, r)
		return
	}
	w.Header().Set("Cache-Control", "no-store")
	render(w, r, views.MailSummary(m))
}

// secured sets the security headers on every response.
func secured(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Security-Policy", contentSecurityPolicy)
		w.Header().Set("X-Content-Type-Options", "nosniff")
		next.ServeHTTP(w, r)
	})
}

// noStore stops the browser from caching responses.
func noStore(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Cache-Control", "no-store")
		next.ServeHTTP(w, r)
	})
}

func render(w http.ResponseWriter, r *http.Request, c templ.Component) {
	w.Header().Set("Content-Type", "text/html; charset=utf-8")
	if err := c.Render(r.Context(), w); err != nil {
		log.Print(err)
	}
}

func env(key, fallback string) string {
	if v := os.Getenv(key); v != "" {
		return v
	}
	return fallback
}

// enabled reads a source switch: "true" turns the source on; unset, empty or
// "false" leaves it off. Any other value is an error, so a typo fails startup
// instead of silently hiding the source.
func enabled(key string) (bool, error) {
	switch v := os.Getenv(key); strings.ToLower(v) {
	case "true":
		return true, nil
	case "", "false":
		return false, nil
	default:
		return false, fmt.Errorf("%s must be true, false or empty, not %s", key, strconv.Quote(v))
	}
}
