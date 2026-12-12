#!/usr/bin/env bash
# Builds the model as one self-contained HTML page that also works in a sandboxed frame (no storage), opening on the
# context map. Usage: docs/architecture/model/build-page.sh [output.html]   (default: docs/architecture/model/dist/cowork-architecture.html)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/dist/cowork-architecture.html}"
tmp="$(mktemp -d "${TMPDIR:-/tmp}/cowork-model.XXXXXX")"
trap 'rm -rf "$tmp"' EXIT
bunx likec4@1.61.1 validate "$here"
bunx likec4@1.61.1 build --output-single-file --use-hash-history --title "CoWork architecture" -o "$tmp" "$here" >/dev/null
mkdir -p "$(dirname "$out")"
python3 - "$tmp/index.html" "$out" <<'PY'
import sys
page = open(sys.argv[1], encoding='utf-8').read()
# A sandboxed frame may not use localStorage or sessionStorage: give the app in-memory stand-ins, and open on the context map.
shim = """<script>
(function () {
  function mem() { var m = new Map(); return { getItem: function (k) { return m.has(String(k)) ? m.get(String(k)) : null; }, setItem: function (k, v) { m.set(String(k), String(v)); }, removeItem: function (k) { m.delete(String(k)); }, clear: function () { m.clear(); }, key: function (i) { return Array.from(m.keys())[i] ?? null; }, get length() { return m.size; } }; }
  ['localStorage', 'sessionStorage'].forEach(function (name) {
    try { window[name].getItem('x'); } catch (e) { Object.defineProperty(window, name, { value: mem(), configurable: true }); }
  });
  if (!location.hash || location.hash === '#' || location.hash === '#/') { try { history.replaceState(null, '', '#/view/index/'); } catch (e) {} }
})();
</script>"""
at = page.index('<head>') + len('<head>')
open(sys.argv[2], 'w', encoding='utf-8').write(page[:at] + shim + page[at:])
PY
echo "Wrote $out"
