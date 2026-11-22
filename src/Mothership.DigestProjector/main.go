package main

import (
	"embed"
	"io/fs"
	"log"
	"net/http"
	"os"

	"mothership/digestprojector/views"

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
	mux.Handle("GET /static/", http.FileServerFS(assets))

	mux.HandleFunc("GET /{$}", func(w http.ResponseWriter, r *http.Request) {
		render(w, r, views.Home())
	})

	return mux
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
