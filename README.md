# Mothership

Mothership reads your Proton Mail inbox, summarizes each mail with a local LLM and shows the result on one overview page.

Everything runs on your own machine or local network. No mail, summary or telemetry is sent to any service outside your local network, and there is no cloud LLM, not even as an option. Mothership only reads mail: it never sends, deletes, moves or flags anything.

Mail is the first source. Calendar, RSS feeds and others are planned (see `BACKLOG.md`).

## What you need

- A Linux server with Docker Engine and Docker Compose v2.
- [Proton Mail Bridge](https://proton.me/mail/bridge) on that server, signed in to your account and running as a systemd service named `proton-bridge.service`. Bridge needs a paid Proton plan.
- [Ollama](https://ollama.com) 0.40 or later, on the server or another machine on your local network.

## Set up

### 1. Clone the repository

```sh
git clone <repository-url> mothership
cd mothership
```

### 2. Pull the models

On the machine that runs Ollama:

```sh
ollama pull qwen3.5:9b
ollama pull pplx-decider-flash
```

Ollama must listen on an address the containers can reach, not only on `127.0.0.1`. Set `OLLAMA_HOST` in Ollama's service (for example `0.0.0.0:11434`) and make sure your firewall does not open port 11434 to the internet.

### 3. Let the containers reach Proton Bridge

Bridge listens on `127.0.0.1` only. A small systemd socket forwards connections from the Docker network to it, without changing Bridge:

```sh
sudo cp deploy/systemd/proton-bridge-docker.* /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now proton-bridge-docker.socket
```

The socket listens on `172.17.0.1:1143`, Docker's default bridge address, and forwards to Bridge's IMAP port `1143`. If either differs on your server (`ip -4 addr show docker0`, and `info` in `proton-bridge --cli`), edit the two files before copying them.

### 4. Fill in your settings

```sh
cd deploy
cp .env.example .env
chmod 600 .env
```

Open `.env` and fill in three values:

- `BRIDGE_USERNAME` and `BRIDGE_PASSWORD`: the IMAP credentials Bridge shows (run `proton-bridge --cli`, then `info`). This is not your Proton account password.
- `BRIDGE_CERTIFICATE_FINGERPRINT`: the SHA-256 fingerprint of Bridge's certificate. Mothership refuses any other certificate. On the server, run:

  ```sh
  openssl s_client -connect 127.0.0.1:1143 -starttls imap </dev/null 2>/dev/null | openssl x509 -noout -fingerprint -sha256 | cut -d= -f2 | tr -d :
  ```

  It prints 64 hexadecimal characters. Paste them as they are.

Everything else has a default. The optional settings are listed, commented out, in `.env.example`.

`.env` holds your Bridge password. It is ignored by git; do not commit or share it. The password reaches the collector as a file in `/run/secrets`, not as an environment variable.

### 5. Start

From the `deploy` folder:

```sh
docker compose up -d --build
```

The first build takes a few minutes. Then open `http://<server>:8080`. Mail appears as it is collected and summarized.

## Day to day

From the `deploy` folder:

| To | Run |
| --- | --- |
| See what is running | `docker compose ps` |
| Read an app's log | `docker compose logs -f collector` |
| Update | `git pull`, then `docker compose up -d --build` |
| Stop | `docker compose down` |

Mail and summaries are kept in the `mothership_kafka-data` volume. `docker compose down -v` deletes them; the next start collects and summarizes the inbox again.

The overview page is published on port 8080 of every network interface of the server. Change it with `MOTHERSHIP_WEB_PORT` in `.env`. The page has no login, so keep the port closed to the internet.

## Troubleshooting

- **`required variable BRIDGE_CERTIFICATE_FINGERPRINT is missing a value`**: `.env` is missing or incomplete. Run `docker compose` from the `deploy` folder.
- **`environment variable "BRIDGE_PASSWORD" required by secret ... is not set`**: fill in `BRIDGE_USERNAME` and `BRIDGE_PASSWORD` in `.env`.
- **The collector stops at startup**: `docker compose logs collector` names the setting that is wrong. A certificate mismatch means the fingerprint in `.env` is not Bridge's.
- **Mail shows no summary**: `docker compose logs summarizer`. Usually Ollama is not reachable from the containers, or a model is not pulled.

## Status

This is a personal learning project. The Docker setup has been tested on Docker Desktop for macOS with a test mail server, not yet on Linux with a real Proton Bridge.

## Development

Development uses .NET Aspire. Run the AppHost (`src/Mothership.AppHost`) to start Kafka, a test mail server with sample mail and all apps. Ollama runs natively on the developer's machine. Build and test instructions are in `CLAUDE.md`; design decisions are in `docs/decisions.md`.
