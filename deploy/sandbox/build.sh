#!/usr/bin/env bash
# Builds a sandbox image a pool starts, one per harness, with rootless podman.
#
#   deploy/sandbox/build.sh                 # tag cowork-sandbox-opencode:2.4.1
#   deploy/sandbox/build.sh --browser       # tag cowork-sandbox-opencode:2.4.1-browser: with a headless Chromium for Preview's actions (~510 MB more)
#   deploy/sandbox/build.sh --claude-code   # tag cowork-sandbox-claude-code:2.1.341: Claude Code through its ACP adapter, on bun
#
# Claude Code's adapter and Claude Code itself come from npm, exactly as deploy/sandbox/claude-code/bun.lock pins them.
# OpenCode 2.4.1 comes from npm (@opencode/cli-linux-x64, the package OpenCode's own v2 installer uses) through fetch-opencode.sh,
# which checks it against the pinned SHA-256; OPENCODE_BIN uses a binary already on this machine instead (it must match too).
# The runner is published self-contained for linux-x64.
set -euo pipefail
REPO="$(cd "$(dirname "$0")/../.." && pwd)"
BROWSER=0 SUFFIX= HARNESS=opencode
# an if, not `$([ … ] && echo …)`: that substitution exits 1 when the test is false, and set -e then ends the script silently
if [ "${1:-}" = "--browser" ]; then BROWSER=1 SUFFIX=-browser; fi
if [ "${1:-}" = "--claude-code" ]; then HARNESS=claude-code; fi
if [ "$HARNESS" = claude-code ]; then TAG="${TAG:-cowork-sandbox-claude-code:2.1.341}"; else TAG="${TAG:-cowork-sandbox-opencode:2.4.1$SUFFIX}"; fi
CTX="${CTX:-$HOME/.cache/cowork-sandbox-build}"

rm -rf "$CTX"; mkdir -p "$CTX/runner"
# a clean Release build every time: an incremental publish once put a stale runner in the image
rm -rf "$REPO/src/CoWork.Runner/obj/Release" "$REPO/src/CoWork.Runner/bin/Release" "$REPO/src/CoWork.Contracts/obj/Release" "$REPO/src/CoWork.Contracts/bin/Release"
if [ "$HARNESS" = claude-code ]; then
  cp "$REPO/deploy/sandbox/Containerfile.claude-code" "$CTX/Containerfile"
  cp -r "$REPO/deploy/sandbox/claude-code" "$CTX/claude-code"
else
  "$REPO/deploy/sandbox/fetch-opencode.sh" "$CTX/opencode"   # downloaded and checked, or OPENCODE_BIN copied and checked
  cp "$REPO/deploy/sandbox/Containerfile" "$CTX/Containerfile"
fi
dotnet publish "$REPO/src/CoWork.Runner/CoWork.Runner.csproj" -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=false -p:DebugType=none -o "$CTX/runner" --nologo -v quiet
podman build --pull=missing --build-arg BROWSER="$BROWSER" -t "$TAG" --label "cowork.image=sandbox-$HARNESS" -f "$CTX/Containerfile" "$CTX"
rm -rf "$CTX"
# an earlier build of this image is left untagged: remove those (only images carrying this label)
podman images -q --filter dangling=true --filter "label=cowork.image=sandbox-$HARNESS" | xargs -r podman rmi >/dev/null 2>&1 || true
echo "Built $TAG"
