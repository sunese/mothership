.PHONY: dev dev-templ dev-css build generate css

dev:
	@$(MAKE) -j2 dev-templ dev-css

dev-templ:
	DEV=1 go tool templ generate --watch --proxy=http://localhost:8080 --cmd="go run ."

dev-css:
	tailwindcss -i assets/app.css -o static/css/app.css --watch=always

build: generate css
	go build -o bin/site .

generate:
	go tool templ generate

css:
	tailwindcss -i assets/app.css -o static/css/app.css --minify
