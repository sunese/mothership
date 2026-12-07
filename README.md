# Mothership

Mothership is a personal assistant that is unlikely to go rogue. Code controls every data flow and starts every LLM call. The LLM never drives the system and has no tools. It reads your mail over IMAP, summarizes each mail with an LLM and shows the result on one overview page.

Mothership aims to keep your data out of the hands of large tech companies. **We strongly recommend running everything, including the models, on your own machine or local network.** This is not enforced: the summarizer sends the text of every mail to whatever Ollama endpoint you configure. It only reads mail: it never sends, deletes, moves or flags anything.

Mail is the first source. Calendar, RSS feeds and others are planned (see `BACKLOG.md`).

## What you need

- A Linux server with Docker Engine and Docker Compose 2.23.1 or later (`docker compose version`).
- An IMAP server on your machine or local network that supports STARTTLS. Implicit TLS (port 993) is not supported. For Proton Mail, see [Proton Mail Bridge](#proton-mail-bridge).
- [Ollama](https://ollama.com) 0.40 or later, preferably on the server or another machine on your local network. If you point `OLLAMA_ENDPOINT` outside it, your mail leaves your network, unencrypted if the URL is `http`. Mothership sends no API key.

## Set up

### 1. Download the deployment files

Mothership runs from published images. You need two files, not the source code:

```sh
mkdir mothership
cd mothership
curl -fsSLO https://raw.githubusercontent.com/sunese/mothership/main/deploy/compose.yaml
curl -fsSLO https://raw.githubusercontent.com/sunese/mothership/main/deploy/.env.example
```

To build the images yourself instead, see [Build from source](#build-from-source).

### 2. Pull the models

On the machine that runs Ollama:

```sh
ollama pull qwen3.5:9b
ollama pull nimble:9b-q4_K_M
```

If Ollama runs on another machine, set `OLLAMA_ENDPOINT` in `.env` (step 3) to its address, for example `http://192.168.1.20:11434`. Ollama there must listen on that address.

If Ollama runs on the server, the containers must be able to reach it: see [Ollama on the server](#ollama-on-the-server).

### 3. Fill in your settings

```sh
cp .env.example .env
chmod 600 .env
```

Open `.env`. A source is on when its credentials are filled in, and off when they are empty. A source that is off is not read, processed or shown. Keep the lines, even when empty: Compose refuses to start if one is missing.

To turn mail on, fill in four values:

- `IMAP_HOST`: the IMAP server's host name or address, as seen from a container. `host.docker.internal` is the Docker host.
- `IMAP_USERNAME` and `IMAP_PASSWORD`: the IMAP credentials.
- `IMAP_CERTIFICATE_FINGERPRINT`: the SHA-256 fingerprint of the IMAP server's certificate. Mothership refuses any other certificate. Run, with your server's host and port:

  ```sh
  openssl s_client -connect <host>:<port> -starttls imap </dev/null 2>/dev/null | openssl x509 -noout -fingerprint -sha256 | cut -d= -f2 | tr -d :
  ```

  It prints 64 hexadecimal characters. Paste them as they are.

If the server does not use port 143, also set `IMAP_PORT`. Everything else has a default. The optional settings are listed, commented out, in `.env.example`.

The first run collects every unread mail in the inbox. To leave out older mail, set `MAIL_SINCE` to a date, for example `2026-12-01`.

`.env` holds your IMAP password. It is ignored by git; do not commit or share it. The password reaches the collector as a file in `/run/secrets`, not as an environment variable.

### 4. Start

From the `mothership` folder:

```sh
docker compose up -d
```

Compose pulls the images from `ghcr.io` (linux/amd64 and linux/arm64). Then open `http://<server>:8080`. Mail appears as it is collected and summarized.

The images are tagged `latest` (built from `main`) and, for each release, with its version (for example `1.2`). To pin a release, set `MOTHERSHIP_VERSION` in `.env`.

## Day to day

From the `mothership` folder:

| To | Run |
| --- | --- |
| See what is running | `docker compose ps` |
| Read an app's log | `docker compose logs -f collector` |
| Update | `curl -fsSLO https://raw.githubusercontent.com/sunese/mothership/main/deploy/compose.yaml`, `docker compose pull`, then `docker compose up -d` |
| Stop | `docker compose down` |

Mail and summaries are kept in the `mothership_kafka-data` volume. `docker compose down -v` deletes them; the next start collects and summarizes the inbox again.

The overview page is published on port 8080 of every network interface of the server. Change it with `MOTHERSHIP_WEB_PORT` in `.env`. The page has no login, so keep the port closed to the internet.

## Dashboard

A standalone [Aspire dashboard](https://aspire.dev/dashboard/standalone/) shows the logs, traces and metrics of the collector and summarizer. The web app sends none.

Open `http://<server>:18888` and enter the token from the dashboard's log:

```sh
docker compose logs dashboard
```

The token is the value after `login?t=`. The login link in the log says `localhost`; from another machine, replace it with the server's name or address. A restart of the dashboard creates a new token.

- The data is kept in memory and lost when the dashboard restarts.
- It holds no mail text, but logs carry mail ids and the typed decisions.
- The page is served over `http`, so the token is sent unencrypted. Keep the port closed to the internet.
- To reach it from the server only, set `MOTHERSHIP_DASHBOARD_PORT=127.0.0.1:18888` in `.env` and use an SSH tunnel: `ssh -L 18888:127.0.0.1:18888 <server>`, then open `http://localhost:18888`. Change the port in the same variable if 18888 is taken.

## Troubleshooting

- **`environment variable "IMAP_PASSWORD" required by secret ... is not set`**: `.env` is missing or a line was removed. Run `docker compose` from the folder with `compose.yaml` and `.env`, and keep `IMAP_USERNAME=` and `IMAP_PASSWORD=` in `.env`, empty if mail is off.
- **The page says no sources are turned on**: fill in a source's credentials in `.env`, then run `docker compose up -d`.
- **The collector or summarizer shows as exited**: with mail off, both exit at once with code 0 and stay stopped. `docker compose logs collector` says "Mail is off".
- **The collector stops at startup**: `docker compose logs collector` names the setting that is wrong. A certificate mismatch means the fingerprint in `.env` is not the server's.
- **Mail shows no summary**: `docker compose logs summarizer`. Usually Ollama is not reachable from the containers (see [Ollama on the server](#ollama-on-the-server)), or a model is not pulled.

## Services on the server's loopback address

Containers cannot reach a service that listens only on the server's `127.0.0.1`, as Ollama does by default and Proton Mail Bridge does. For each, `deploy/systemd/` has a small systemd socket that forwards connections from Docker to the service, without changing the service. Install only the ones you need.

| Service | Files | Forwards `172.17.0.1` port | To `127.0.0.1` port |
| --- | --- | --- | --- |
| Ollama | `ollama-docker.*` | `11434` | `11434` |
| Proton Mail Bridge | `proton-bridge-docker.*` | `1143` | `1143` |

`172.17.0.1` is Docker's default bridge address. If it or a port differs on your server (`ip -4 addr show docker0`), edit the two files before copying them. Every container on the server can connect through a forwarder. If the server runs a firewall, it must allow connections from Docker containers to the forwarded port.

To install one, download its two files and enable the socket. This is for Ollama; for Bridge, replace `ollama-docker` with `proton-bridge-docker`:

```sh
curl -fsSLO https://raw.githubusercontent.com/sunese/mothership/main/deploy/systemd/ollama-docker.socket
curl -fsSLO https://raw.githubusercontent.com/sunese/mothership/main/deploy/systemd/ollama-docker.service
sudo cp ollama-docker.* /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now ollama-docker.socket
```

To remove it:

```sh
sudo systemctl disable --now ollama-docker.socket
sudo systemctl stop ollama-docker.service
sudo rm /etc/systemd/system/ollama-docker.*
sudo systemctl daemon-reload
```

Why it is set up this way is in `docs/decisions.md`.

### Ollama on the server

First test whether a container can already reach it:

```sh
docker run --rm --add-host=host.docker.internal:host-gateway curlimages/curl --silent --show-error --max-time 5 http://host.docker.internal:11434/api/version
```

If it prints a version, there is nothing to do. If it fails, install the Ollama forwarder and run the test again. Ollama's `OLLAMA_HOST` stays as it is; if it uses another port, change the port in both files.

### Proton Mail Bridge

[Proton Mail Bridge](https://proton.me/mail/bridge) (paid Proton plan) gives a Proton Mail account an IMAP server on `127.0.0.1`. Install its forwarder, which assumes Bridge runs as a systemd service named `proton-bridge.service`. `info` in `proton-bridge --cli` shows Bridge's IMAP port.

Then, in `.env`:

- `IMAP_HOST=host.docker.internal` and `IMAP_PORT=1143`.
- `IMAP_USERNAME` and `IMAP_PASSWORD`: the IMAP credentials Bridge shows (run `proton-bridge --cli`, then `info`). This is not your Proton account password.
- `IMAP_CERTIFICATE_FINGERPRINT`: run the `openssl` command above on the server with `127.0.0.1:1143`.

## Build from source

Clone the repository and run Compose with `compose.build.yaml`, which builds the app images from the source instead of pulling them:

```sh
git clone https://github.com/sunese/mothership.git
cd mothership/deploy
cp .env.example .env
chmod 600 .env
docker compose -f compose.yaml -f compose.build.yaml up -d
```

Fill in `.env` as in [step 3](#3-fill-in-your-settings). The first build takes a few minutes. To update, run `git pull` and the same `docker compose` command. The other commands in [Day to day](#day-to-day) work as they are, from the `deploy` folder.

## Status

This is a personal learning project. The Docker setup has been tested on Docker Desktop for macOS with a test mail server, not yet on Linux or with a real IMAP server.

## Development

Development uses .NET Aspire. Run the AppHost (`src/Mothership.AppHost`) to start Kafka, a test mail server with sample mail and all apps. Ollama runs natively on the developer's machine. Build and test instructions are in `CLAUDE.md`; design decisions are in `docs/decisions.md`.

- **Images.** `.github/workflows/publish-images.yml` builds the collector, summarizer and web images on every pull request. A merge to `main` publishes them to `ghcr.io` as `latest`. A tag such as `v1.2.3` publishes `1.2.3` and `1.2`.
- **Compose.** `compose.yaml` alone runs the published images, not your local code. Use the AppHost for development. To test a change to the deployment, build your own images: `docker compose -f compose.yaml -f compose.build.yaml up -d` from `deploy/`. Users download `compose.yaml` from `main`, so it must work with the `latest` images.
- **Topics.** `dev/kafka-init/create-topics.sh` creates the Kafka topics for the AppHost and the integration tests. `deploy/compose.yaml` holds a copy, with each `$` written as `$$`. Change both.
