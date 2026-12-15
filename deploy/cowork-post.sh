#!/usr/bin/env bash
# cowork-post: post in a CoWork channel as a service (such as checkout-app CI), with the job's own short-lived OIDC token.
# Nothing is stored for the job: an admin trusted its issuer and claims under Server settings › Services (docs/services.md).
#
#   cowork-post [--server URL] [--channel NAME] [--token TOKEN | --token-file FILE] [--audience AUD] [--client-id ID] "text"
#
# The server is --server or $COWORK_URL. The token is, in order: --token, --token-file, $COWORK_TOKEN, or one asked of the job's runner
# when it offers one (a repository host's workflow with `permissions: id-token: write`), for the audience (--audience, $COWORK_AUDIENCE,
# or the server's address). The channel is --channel or $COWORK_CHANNEL. The client id makes a retried post the same post: --client-id,
# or by default the CI run's id and attempt and a hash of the channel and text ($COWORK_RUN_ID/$COWORK_RUN_ATTEMPT, else the runner's own);
# outside a CI run there is none. Needs bash and curl.
set -euo pipefail

server="${COWORK_URL:-}" channel="${COWORK_CHANNEL:-}" token="${COWORK_TOKEN:-}" token_file="" audience="${COWORK_AUDIENCE:-}" text="" client_id=""
usage() { sed -n '2,11p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
while [ $# -gt 0 ]; do
  case "$1" in
    --server) server="$2"; shift 2 ;;
    --channel) channel="$2"; shift 2 ;;
    --token) token="$2"; shift 2 ;;
    --token-file) token_file="$2"; shift 2 ;;
    --audience) audience="$2"; shift 2 ;;
    --client-id) client_id="$2"; shift 2 ;;
    -h|--help) usage ;;
    --) shift; text="$*"; break ;;
    -*) echo "cowork-post: unknown option $1" >&2; usage ;;
    *) text="${text:+$text }$1"; shift ;;
  esac
done
[ -n "$server" ] || { echo "cowork-post: say which server (--server or COWORK_URL)." >&2; exit 2; }
[ -n "$channel" ] || { echo "cowork-post: say which channel (--channel or COWORK_CHANNEL)." >&2; exit 2; }
[ -n "$text" ] || { echo "cowork-post: say what to post." >&2; exit 2; }
server="${server%/}"
audience="${audience:-$server}"

if [ -n "$token_file" ]; then token="$(tr -d '\r\n' < "$token_file")"; fi
if [ -z "$token" ] && [ -n "${ACTIONS_ID_TOKEN_REQUEST_URL:-}" ] && [ -n "${ACTIONS_ID_TOKEN_REQUEST_TOKEN:-}" ]; then
  # the job's runner hands out a token for an audience: a few minutes long, for this job only
  answer="$(curl -fsS -G -H "Authorization: bearer ${ACTIONS_ID_TOKEN_REQUEST_TOKEN}" --data-urlencode "audience=${audience}" "${ACTIONS_ID_TOKEN_REQUEST_URL}")"
  token="$(printf '%s' "$answer" | sed -n 's/.*"value"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')"
fi
[ -n "$token" ] || { echo "cowork-post: no token. Pass --token or --token-file, set COWORK_TOKEN, or let the job ask its runner for one." >&2; exit 2; }

# the same run, attempt, channel and text: the same post, however often the job sends it
run="${COWORK_RUN_ID:-${GITHUB_RUN_ID:-${CI_PIPELINE_ID:-}}}" attempt="${COWORK_RUN_ATTEMPT:-${GITHUB_RUN_ATTEMPT:-${CI_JOB_ID:-}}}"
if [ -z "$client_id" ] && [ -n "$run" ]; then
  digest="$( { printf '%s\n%s' "${channel#\#}" "$text" | sha256sum 2>/dev/null || printf '%s\n%s' "${channel#\#}" "$text" | shasum -a 256; } | cut -c1-16)"
  client_id="${run}-${attempt:-1}-${digest}"
fi
[ "${#client_id}" -le 64 ] || { echo "cowork-post: the client id is longer than 64 characters." >&2; exit 2; }

json() { local s="$1"; s="${s//\\/\\\\}"; s="${s//\"/\\\"}"; s="${s//$'\n'/\\n}"; s="${s//$'\r'/\\r}"; s="${s//$'\t'/\\t}"; printf '"%s"' "$s"; }
body="{\"channel\":$(json "${channel#\#}"),\"body\":$(json "$text")${client_id:+,\"clientId\":$(json "$client_id")}}"

out="$(mktemp)"; trap 'rm -f "$out"' EXIT
# with a client id, trying again is safe: a post that already went through answers as it did the first time
retry=(); [ -n "$client_id" ] && retry=(--retry 3 --retry-connrefused)
status="$(curl -sS "${retry[@]}" -o "$out" -w '%{http_code}' -X POST "$server/api/services/posts" \
  -H "Authorization: Bearer $token" -H 'Content-Type: application/json' --data-binary "$body")" || { echo "cowork-post: couldn't reach $server." >&2; exit 1; }
if [ "$status" = 200 ]; then
  echo "Posted in #${channel#\#}."
else
  error="$(sed -n 's/.*"error"[[:space:]]*:[[:space:]]*"\(.*\)".*/\1/p' "$out")"
  echo "cowork-post: $status ${error:-$(cat "$out")}" >&2
  exit 1
fi
