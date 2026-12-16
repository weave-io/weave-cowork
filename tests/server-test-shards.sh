#!/usr/bin/env bash
# The server's tests, split by bounded context into shards that CI runs side by side (.github/workflows/ci.yml).
# `tests/server-test-shards.sh <shard>` prints that shard's `dotnet test --filter`; `tests/server-test-shards.sh` lists the shards.
#
# Each named shard takes the test namespaces listed for it. The last shard, "rest", takes every test in none of them:
# the root namespace, and any context added later, so a new namespace is never left out of CI.
# Keep the shards about even (each test starts a server, about 0.85 s): on 15 December 2026, from CI's server.trx,
#   conversation 6.8 min, artifacts 6.3, sandboxing 6.6, rest (Agents 3.2, Projects 2.0, Connections 1.7) 6.9.
# By 16 December 2026 rest took 18 minutes of its 20 (Agents had grown with memory and the library), so Agents has a shard of its own.
set -euo pipefail

declare -A SHARDS=(
  [conversation]="Conversation Voice Runners Hosting"
  [artifacts]="Artifacts Identity"
  [sandboxing]="Sandboxing EventStore"
  [agents]="Agents"
)
ORDER=(conversation artifacts sandboxing agents rest)
PREFIX=CoWork.Server.Tests

if [ $# -eq 0 ]; then printf '%s\n' "${ORDER[@]}"; exit 0; fi

join() { local sep="$1"; shift; local out="$1"; shift; for x in "$@"; do out+="$sep$x"; done; echo "$out"; }

case "$1" in
  rest)
    parts=()
    for s in "${!SHARDS[@]}"; do for ns in ${SHARDS[$s]}; do parts+=("FullyQualifiedName!~$PREFIX.$ns."); done; done
    join '&' "${parts[@]}";;
  *)
    [ -n "${SHARDS[$1]:-}" ] || { echo "No shard called '$1'. The shards: ${ORDER[*]}" >&2; exit 2; }
    parts=()
    for ns in ${SHARDS[$1]}; do parts+=("FullyQualifiedName~$PREFIX.$ns."); done
    join '|' "${parts[@]}";;
esac
