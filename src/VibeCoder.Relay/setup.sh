#!/bin/sh
set -eu
cd "$(dirname "$0")"
umask 077
if [ ! -f .env ]; then
    domain=${1:-}
    case "$domain" in
      ""|*[!0-9A-Za-z.-]*|.*|*..*|*.) echo "Usage: sh setup.sh relay.example.org" >&2; exit 1 ;;
    esac
    token=$(openssl rand -hex 32)
    set -C
    printf 'RELAY_DOMAIN=%s\nVIBECODER_RELAY_TOKEN=%s\n' "$domain" "$token" > .env
fi
docker compose config --quiet
docker compose up -d --build
echo "VibeCoder Relay started. Keep .env private and use its token on the desktop only."
