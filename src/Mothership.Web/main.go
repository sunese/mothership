package main

import (
	"embed"
	"io/fs"
	"log"
	"net/http"
	"os"

	"mothership/web/views"

	"github.com/a-h/templ"
)

//go:embed static
var embedded embed.FS

func main() {
	addr := env("ADDR", "localhost:8080")
	log.Printf("listening on http://%s", addr)
	log.Fatal(http.ListenAndServe(addr, newHandler()))
}

func newHandler() http.Handler {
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
		render(w, r, views.Home())
	})

	return mux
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
