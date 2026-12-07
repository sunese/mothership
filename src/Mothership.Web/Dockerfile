# Build context is this folder.
# Templ files are generated with the templ version pinned in go.mod. CSS is built with the
# Tailwind standalone CLI, pinned by version and SHA-256 from the release's sha256sums.txt:
# https://github.com/tailwindlabs/tailwindcss/releases/tag/v4.3.3
FROM --platform=$BUILDPLATFORM golang:1.27 AS build
ARG BUILDARCH
ARG TARGETOS
ARG TARGETARCH
ARG TAILWIND_VERSION=v4.3.3
WORKDIR /source

RUN case "$BUILDARCH" in \
      amd64) asset=tailwindcss-linux-x64; sha=dc61b3ac6b8c9ca874c0cc4c57b2409791a64c5540404ca5f5367360babc313a ;; \
      arm64) asset=tailwindcss-linux-arm64; sha=55fd0b241214eff3de1e8ee4f22796662f2d2e7a49bcfca7477cfd0bac398195 ;; \
      *) echo "unsupported build architecture: $BUILDARCH" >&2; exit 1 ;; \
    esac \
    && curl -fsSL -o /usr/local/bin/tailwindcss "https://github.com/tailwindlabs/tailwindcss/releases/download/$TAILWIND_VERSION/$asset" \
    && echo "$sha  /usr/local/bin/tailwindcss" | sha256sum -c - \
    && chmod +x /usr/local/bin/tailwindcss

COPY go.mod go.sum ./
RUN go mod download

COPY . .
RUN go tool templ generate
RUN tailwindcss -i assets/app.css -o static/css/app.css --minify
RUN CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -o /out/web .

# Static base image without a shell, running as the non-root user 65532.
# https://github.com/GoogleContainerTools/distroless
FROM gcr.io/distroless/static-debian13:nonroot
COPY --from=build /out/web /web
USER nonroot:nonroot
ENTRYPOINT ["/web"]
