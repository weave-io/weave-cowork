#!/usr/bin/env python3
"""A scripted harness for the canvas end-to-end checks (tests/e2e/canvas.mjs). It speaks ACP over stdio like a real harness, with no model:
each prompt names a scenario as `canvas:<name>`, and the scenario writes files in the thread's workspace and calls CoWork's tools for real,
through the MCP server the runner passes in session/new `mcpServers` (the runner's local relay, Acp/LocalMcp.cs, which forwards to /mcp).

A scenario is a function decorated with @scenario("<name>") that gets a Turn: turn.say(text), turn.write(path, text), turn.tool(name, args)
(an MCP tools/call, shown in the thread as a tool row; returns (text, is_error)), turn.prompt (what it was asked) and turn.memory (a dict the
session keeps between turns, as a model keeps its context). To cover a new CoWork tool, add a scenario here and a step in
canvas.mjs that asks for it. Standard library only (CI runs it with the image's python3)."""
import json, os, re, socket, subprocess, sys, time, urllib.request

SCENARIOS = {}
def scenario(name):
    def register(f): SCENARIOS[name] = f; return f
    return register

def send(o): sys.stdout.write(json.dumps(o) + "\n"); sys.stdout.flush()


class Mcp:
    """CoWork's tools over MCP's Streamable HTTP (JSON answers), with the URL and headers the runner gave this session."""
    def __init__(self, server):
        self.url = server["url"]; self.headers = {h["name"]: h["value"] for h in server.get("headers", [])}; self.next = 0; self.ready = False

    def call(self, method, params=None, notify=False):
        body = {"jsonrpc": "2.0", "method": method, **({"params": params} if params is not None else {})}
        if not notify: self.next += 1; body["id"] = self.next
        req = urllib.request.Request(self.url, data=json.dumps(body).encode(), method="POST",
                                     headers={**self.headers, "Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
        with urllib.request.urlopen(req, timeout=180) as r:
            raw = r.read().decode()
        if notify or not raw: return None
        answer = json.loads(raw)
        if "error" in answer: raise RuntimeError(f"{method}: {answer['error'].get('message')}")
        return answer["result"]

    def tool(self, name, args):
        if not self.ready:
            self.call("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "scripted-canvas-agent", "version": "1"}})
            self.call("notifications/initialized", notify=True); self.ready = True
        result = self.call("tools/call", {"name": name, "arguments": args})
        self.images = [c for c in result.get("content", []) if c.get("type") == "image"]       # a screenshot comes back as an image, beside the text
        return "".join(c.get("text", "") for c in result.get("content", [])), bool(result.get("isError"))


class Turn:
    def __init__(self, sid, cwd, mcp, prompt="", memory=None):
        self.sid, self.cwd, self.mcp, self.calls, self.prompt = sid, cwd, mcp, 0, prompt
        self.memory = memory if memory is not None else {}       # what the session remembers between turns, like a model's context

    def update(self, u): send({"jsonrpc": "2.0", "method": "session/update", "params": {"sessionId": self.sid, "update": u}})
    def say(self, text): self.update({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": text}})

    def write(self, path, text):
        full = os.path.join(self.cwd, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8") as f: f.write(text)

    def tool(self, name, args):
        self.calls += 1; tid = f"canvas-{self.calls}"
        self.update({"sessionUpdate": "tool_call", "toolCallId": tid, "title": name, "kind": "other", "status": "pending", "locations": [], "rawInput": {}})
        self.update({"sessionUpdate": "tool_call_update", "toolCallId": tid, "status": "in_progress", "kind": "other", "title": name, "rawInput": args})
        if self.mcp is None: text, error = "This session has no CoWork tools (the runner passed no MCP server).", True
        else:
            try: text, error = self.mcp.tool(name, args)
            except Exception as e: text, error = f"{name} failed: {e}", True
        self.update({"sessionUpdate": "tool_call_update", "toolCallId": tid, "status": "failed" if error else "completed",
                     "content": [{"type": "content", "content": {"type": "text", "text": text}}]})
        return text, error

    def edit(self, path, text):
        """Writes a file as a harness's edit tool does: a tool row in the thread around the write (ToolCallStarted, ToolCallFinished)."""
        self.calls += 1; tid = f"edit-{self.calls}"
        self.update({"sessionUpdate": "tool_call", "toolCallId": tid, "title": f"Edit {path}", "kind": "edit", "status": "pending", "locations": [{"path": path}], "rawInput": {}})
        self.write(path, text)
        self.update({"sessionUpdate": "tool_call_update", "toolCallId": tid, "status": "completed", "kind": "edit", "title": f"Edit {path}"})

    def read(self, path):
        with open(os.path.join(self.cwd, path), encoding="utf-8") as f: return f.read()

    def show(self, path, title, done):
        """cowork_show, then say how it went: `done` when it worked, CoWork's own words when it didn't."""
        text, error = self.tool("cowork_show", {"path": path, "title": title})
        self.say(f"I couldn't show it: {text}" if error else done)


# ---- slice 1: what exists today, an artifact canvas from cowork_show ----

PAGE = """<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>Tax APIs compared</title><link rel="stylesheet" href="style.css"></head>
<body><main>
<h1 data-testid="report-title">Tax APIs compared</h1>
<p class="lede">Three tax APIs for EU refunds, for Lumen Labs finance. Figures are invented for this check.</p>
<img src="chart.svg" alt="Cost per 1,000 calls" width="420" height="150">
<table><thead><tr><th>Provider</th><th>Partial refunds</th><th>Cost per 1,000 calls</th></tr></thead>
<tbody><tr><td>Tallyrate</td><td>Yes</td><td>€1.20</td></tr><tr><td>Levy.io</td><td>No</td><td>€0.80</td></tr><tr><td>Vatbook</td><td>Yes</td><td>€1.50</td></tr></tbody></table>
</main></body></html>
"""
# The page's colours and its dark rules are in its linked stylesheet, so the check proves CoWork's theme reaches a page's own files (#73).
STYLE = """:root { color-scheme: light dark; --bg: #fbfaf7; --text: #1d1c1a; --muted: #6b6760; --rule: #e4e1da; }
@media (prefers-color-scheme: dark) { :root { --bg: #17171b; --text: #ecebe7; --muted: #a29e96; --rule: #2e2e35; } }
body { margin: 0; background: var(--bg); color: var(--text); font: 15px/1.55 system-ui, sans-serif; }
main { max-width: 640px; margin: 0 auto; padding: 32px 24px; }
h1 { font-size: 26px; margin: 0 0 6px; } .lede { color: var(--muted); margin: 0 0 20px; }
img { display: block; margin: 0 0 20px; max-width: 100%; }
table { border-collapse: collapse; width: 100%; } th, td { text-align: left; padding: 8px 10px; border-bottom: 1px solid var(--rule); }
th { color: var(--muted); font-weight: 600; font-size: 13px; }
"""
CHART = """<svg xmlns="http://www.w3.org/2000/svg" width="420" height="150" viewBox="0 0 420 150" font-family="system-ui, sans-serif" font-size="13">
<rect x="0" y="0" width="420" height="150" fill="none"/>
<g fill="#3f6fb5"><rect x="110" y="16" width="192" height="28" rx="3"/><rect x="110" y="60" width="128" height="28" rx="3"/><rect x="110" y="104" width="240" height="28" rx="3"/></g>
<g fill="#6b6760"><text x="0" y="35">Tallyrate</text><text x="0" y="79">Levy.io</text><text x="0" y="123">Vatbook</text>
<text x="310" y="35">€1.20</text><text x="246" y="79">€0.80</text><text x="358" y="123">€1.50</text></g>
</svg>
"""

@scenario("show-page")
def show_page(turn):
    turn.say("Writing the report as a page. ")
    turn.write("reports/tax-apis/index.html", PAGE); turn.write("reports/tax-apis/style.css", STYLE); turn.write("reports/tax-apis/chart.svg", CHART)
    turn.show("reports/tax-apis/index.html", "Tax APIs compared", "The report is beside the thread: three providers, with the cost of each.")

@scenario("show-document")
def show_document(turn):
    turn.write("reviews/tax/review.md", "# Review of src/tax.ts\n\nRounding happens per line, so a partial refund can be a cent out.\n\n"
               "- `roundTax` rounds each line to the cent.\n- The cart rounds the total again.\n\n"
               "| Case | Lines | Off by |\n|------|-------|--------|\n| Full refund | 3 | €0.00 |\n| Partial refund | 2 of 3 | €0.01 |\n")
    turn.show("reviews/tax/review.md", "Review of src/tax.ts", "The review is beside the thread.")

SPEC = """# Split payments

Lumen Labs · checkout-app · draft

## Summary

Let a buyer pay for one order with two cards, choosing how much goes on each. It replaces the "use another card" retry we show today when the first card is declined for the full amount, which loses about one order in forty at checkout.

## Who pays what

On the payment step, "Split between two cards" opens a second card form under the first. The buyer types the amount for the first card; the second takes the rest.

Both cards are checked before we show the split as possible: a card that can't take its share says so beside its form, not after the buyer presses Pay.

## Rounding

Shares are in the order's currency, to its smallest unit. A share of a third of 10.00 is 3.33, so one cent has to go somewhere: it goes on the first card, and the receipt shows both shares exactly.

## Refunds

A refund goes back to the cards in the same proportions, newest card first when the amount doesn't split evenly. A partial refund of one line never touches the other card when one card can take it alone.

## Edge cases

- One card expires between the check and the charge.
- The second card is declined after the first was charged: we release the first and say so.
- The buyer changes the cart while the split form is open.

## Rollout

Behind the `split-payments` flag, for Lumen Labs staff first, then five percent of buyers in the EU for two weeks, then everyone.

## Open questions

- Do we let a gift card be one of the two?
- Who answers the support tickets in the first week?
"""

@scenario("show-spec")
def show_spec(turn):
    turn.write("specs/split-payments.md", SPEC)
    turn.show("specs/split-payments.md", "Split payments spec", "The spec is beside the thread.")

# ---- search: an artifact found by its title and path (tests/e2e/search-documents.mjs) ----

PACKAGING = """# Packaging tiers compared

Three tiers for Lumen Labs' checkout app. Figures are invented for this check.

| Tier | Seats | A month |
|------|-------|---------|
| Starter | 3 | €0 |
| Team | 25 | €12 a seat |
| Business | Unlimited | €20 a seat |
"""

@scenario("show-packaging")
def show_packaging(turn):
    turn.write("pricing/packaging-tiers.md", PACKAGING)
    turn.show("pricing/packaging-tiers.md", "Packaging tiers compared", "The comparison is beside the thread.")

# ---- writing together: a document people write in, through cowork_doc_read, _suggest and _edit (the document's canvas id in the prompt) ----

def document_of(turn):
    return int((re.search(r"document (\d+)", turn.prompt) or [None, 0])[1])

@scenario("doc-suggest")
def doc_suggest(turn):
    """Reads the spec, then suggests an edge case after the last one, and a sentence in Rounding."""
    doc = document_of(turn)
    text, error = turn.tool("cowork_doc_read", {"canvasId": doc})
    if error: turn.say(f"I couldn't read the document: {text}"); return
    last = "- The buyer changes the cart while the split form is open."
    if last not in text: turn.say("The edge cases aren't where I expected them; I left the document as it is."); return
    turn.tool("cowork_doc_suggest", {"canvasId": doc, "find": last, "replace": last + "\n- A card's currency isn't the order's: the share is converted first."})
    turn.tool("cowork_doc_suggest", {"canvasId": doc, "find": "it goes on the first card", "replace": "it goes on the card with the larger share"})
    turn.say("I suggested an edge case and a change to Rounding; accept or reject them in the document.")

@scenario("doc-edit")
def doc_edit(turn):
    """Reads the spec and adds a line to Rollout, directly (a person let it write here)."""
    doc = document_of(turn)
    text, error = turn.tool("cowork_doc_read", {"canvasId": doc})
    if error: turn.say(f"I couldn't read the document: {text}"); return
    edited, error = turn.tool("cowork_doc_edit", {"canvasId": doc, "find": "then everyone.", "replace": "then everyone. Support gets the runbook a week before."})
    turn.say("I added the support runbook to Rollout." if not error else f"I couldn't change it: {edited}")

# a Word file (writing together, decision 7: read only in the artifact viewer): the smallest .docx Word opens, made here with zipfile
WORD_XML = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>'
    '<w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Refund policy</w:t></w:r></w:p>'
    '<w:p><w:r><w:t>A refund goes back to the cards in the same proportions.</w:t></w:r></w:p>'
    '<w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Partial refunds</w:t></w:r><w:r><w:t> of one line touch one card.</w:t></w:r></w:p></w:body></w:document>')

@scenario("show-word")
def show_word(turn):
    import io, zipfile
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", '<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
            '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>'
            '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>')
        z.writestr("_rels/.rels", '<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>')
        z.writestr("word/document.xml", WORD_XML)
    full = os.path.join(turn.cwd, "policies/refunds.docx")
    os.makedirs(os.path.dirname(full), exist_ok=True)
    with open(full, "wb") as f: f.write(buf.getvalue())
    turn.show("policies/refunds.docx", "Refund policy", "The refund policy is beside the thread.")

@scenario("show-table")
def show_table(turn):
    turn.write("data/refunds.csv", "order,customer,amount,tax\nLL-1042,Rosa Delgado,€48.00,€8.33\nLL-1043,Sam Okafor,€12.50,€2.17\n"
               "LL-1047,\"Lumen Labs, Inc.\",€230.00,€39.92\n")
    turn.show("data/refunds.csv", "Refunds this week", "This week's refunds are beside the thread.")


# ---- slice 2: a plan, a canvas of a frame kind, through cowork_canvas_kinds, _open and _read ----

Q1_LAUNCH = {"steps": [
    {"text": "Compare three tax APIs", "owner": "researcher", "done": True},
    {"text": "Tax rounding", "owner": "rosa", "done": False},
    {"text": "Wire Levy into src/tax.ts behind a flag", "owner": "researcher", "done": False},
    {"text": "Tell support what changes on receipts", "owner": "sam", "done": False},
]}

@scenario("open-plan")
def open_plan(turn):
    """Looks up the kinds, opens the plan "Q1 launch" with four steps, and reads it once, so its next read says what changed since."""
    kinds, error = turn.tool("cowork_canvas_kinds", {})
    if error or "\nplan:" not in kinds: turn.say(f"I can't open a plan in this thread: {kinds}"); return
    text, error = turn.tool("cowork_canvas_open", {"kind": "plan", "input": {"name": "Q1 launch"}, "state": Q1_LAUNCH})
    if error: turn.say(f"I couldn't open the plan: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["plan"] = canvas
    turn.tool("cowork_canvas_read", {"canvasId": canvas})
    turn.say(f"The plan Q1 launch is beside the thread (canvas {canvas}): {len(Q1_LAUNCH['steps'])} steps, one of them done. Tick them as you go.")

@scenario("read-plan")
def read_plan(turn):
    """Reads the plan again and says what people changed since its last read, in CoWork's own words."""
    canvas = turn.memory.get("plan") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_read", {"canvasId": canvas})
    if error: turn.say(f"I couldn't read the plan: {text}"); return
    changes = re.findall(r"^- (version \d+, by [^:]+: .+)$", text, re.M)
    turn.say("Since I last read the plan: " + "; ".join(changes) + "." if changes else "Nobody changed the plan since I last read it.")



# ---- slice 3: Diagram, as its own kind and as the viewer for a .mmd artifact ----

CHECKOUT_FLOW = """flowchart TD
  cart[Cart] --> addr[Shipping address] --> tax[Tax quote]
  tax -. quote .-> levy([Levy API])
  tax --> pay(Payment) --> paid{Paid?}
  paid -->|yes| receipt[Receipt]
  paid -->|no| err[Show the error] --> pay
"""

@scenario("show-diagram-file")
def show_diagram_file(turn):
    """Writes the checkout flow as a .mmd file and shows it: Diagram, which ships with CoWork, is its viewer."""
    turn.write("docs/checkout-flow.mmd", CHECKOUT_FLOW)
    turn.show("docs/checkout-flow.mmd", "Checkout flow", "The checkout flow is beside the thread, as a diagram.")

@scenario("open-diagram")
def open_diagram(turn):
    """Opens a Diagram, "Refund flow", drawn from its state's source, then adds a step to it."""
    text, error = turn.tool("cowork_canvas_open", {"kind": "diagram", "input": {"name": "Refund flow"},
        "state": {"source": "flowchart LR\n  ask[Refund asked] --> check{Within 30 days?}\n  check -->|yes| refund(Refund)\n  check -->|no| support[Support decides]\n"}})
    if error: turn.say(f"I couldn't open the diagram: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["diagram"] = canvas
    text, error = turn.tool("cowork_canvas_write", {"canvasId": canvas, "ifVersion": 1, "patch": [{"op": "replace", "path": "/source",
        "value": "flowchart LR\n  ask[Refund asked] --> check{Within 30 days?}\n  check -->|yes| refund(Refund) --> mail([Receipt by email])\n  check -->|no| support[Support decides]\n"}]})
    if error: turn.say(f"I couldn't change the diagram: {text}"); return
    turn.say(f"The diagram Refund flow is beside the thread (canvas {canvas}), with the receipt step added.")



# ---- slice 3: the custom Board, installed by an admin and turned on by a lead ----

LAUNCH_BOARD = {
    "columns": [{"id": "todo", "name": "To do"}, {"id": "doing", "name": "Doing"}, {"id": "done", "name": "Done"}],
    "cards": [
        {"id": "c1", "text": "Price page copy for EU customers", "column": "todo", "owner": "sam"},
        {"id": "c2", "text": "Tell support what changes", "column": "todo", "owner": "rosa"},
        {"id": "c3", "text": "Refund rounding check", "column": "todo", "owner": "alex"},
        {"id": "c4", "text": "Levy adapter behind a flag", "column": "doing", "owner": "researcher"},
        {"id": "c5", "text": "Review the checkout flow", "column": "doing", "owner": "rosa"},
        {"id": "c6", "text": "Compare three tax APIs", "column": "done", "owner": "researcher"},
    ],
}

@scenario("open-notes")
def open_notes(turn):
    """Finds Notes among the kinds this project has and opens the wall "Launch retro" (its state is shared: people write it, the agent can't)."""
    kinds, error = turn.tool("cowork_canvas_kinds", {})
    if error or "\nnotes:" not in kinds: turn.say(f"Notes isn't a kind I can open here: {kinds}"); return
    text, error = turn.tool("cowork_canvas_open", {"kind": "notes", "input": {"name": "Launch retro"}})
    if error: turn.say(f"I couldn't open the wall: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1])
    turn.say(f"The wall Launch retro is beside the thread (canvas {canvas}). Add your notes; you'll see each other's as you type.")

@scenario("open-board")
def open_board(turn):
    """Finds Board among the kinds this project has, opens "Launch board" with six cards, and reads it once."""
    kinds, error = turn.tool("cowork_canvas_kinds", {})
    if error or "\nboard:" not in kinds: turn.say(f"Board isn't a kind I can open here: {kinds}"); return
    text, error = turn.tool("cowork_canvas_open", {"kind": "board", "input": {"name": "Launch board"}, "state": LAUNCH_BOARD})
    if error: turn.say(f"I couldn't open the board: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["board"] = canvas
    turn.tool("cowork_canvas_read", {"canvasId": canvas})
    turn.say(f"The board Launch board is beside the thread (canvas {canvas}): {len(LAUNCH_BOARD['cards'])} cards. Move them as you go.")

@scenario("read-board")
def read_board(turn):
    """Reads the board again and says what people moved since its last read, in CoWork's own words."""
    canvas = turn.memory.get("board") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_read", {"canvasId": canvas})
    if error: turn.say(f"I couldn't read the board: {text}"); return
    changes = re.findall(r"^- (version \d+, by [^:]+: .+)$", text, re.M)
    turn.say("Since I last read the board: " + "; ".join(changes) + "." if changes else "Nobody moved anything on the board since I last read it.")


# ---- slice 4: Changes, the workspace's diff against its branch base, live from the runner ----
# The workspace is a worktree of the e2e's checkout-app repository (canvas-workspace.mjs), with src/tax.ts and test/tax.test.ts on main.

LEVY = """import type { Cart, Address } from '../types'

export interface LevyQuote { amount: number; rate: number; region: string }

export async function levyQuote(cart: Cart, to: Address): Promise<LevyQuote> {
  const lines = cart.lines.map(l => ({ sku: l.sku, net: l.net }))
  const res = await fetch(`${LEVY_URL}/quote`, { method: 'POST', body: JSON.stringify({ lines, to }) })
  if (!res.ok) throw new TaxQuoteError('Levy', res.status)
  return res.json()
}
"""

@scenario("open-changes")
def open_changes(turn):
    """Adds the Levy adapter, uses it in src/tax.ts behind a flag, and opens Changes beside the thread."""
    turn.edit("src/tax/levy.ts", LEVY)
    tax = turn.read("src/tax.ts")
    turn.edit("src/tax.ts", "import { levyQuote } from './tax/levy'\nimport { flags } from './flags'\n" + tax.replace(
        "  return round(cart.subtotal * rateFor(to.country))\n",
        "  if (flags.levyTax) return round((await levyQuote(cart, to)).amount)\n  return round(cart.subtotal * rateFor(to.country))\n"))
    text, error = turn.tool("cowork_canvas_open", {"kind": "changes", "input": {}})
    if error: turn.say(f"I couldn't open Changes: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["changes"] = canvas
    turn.say(f"Levy is wired into src/tax.ts behind the levyTax flag. Changes is beside the thread (canvas {canvas}), and it follows my workspace.")

@scenario("edit-tests")
def edit_tests(turn):
    """Changes the tax test to turn the flag on: Changes shows it once the edit is done."""
    test = turn.read("test/tax.test.ts")
    turn.edit("test/tax.test.ts", test.replace("    const tax = await taxFor(aCart(3), anAddress('DE'))\n",
        "    flags.levyTax = true\n    const tax = await taxFor(aCart(3), anAddress('DE'))\n"))
    turn.say("The tax test turns the levyTax flag on now.")

@scenario("read-changes")
def read_changes(turn):
    """Reads Changes and says its summary line, in CoWork's own words."""
    canvas = turn.memory.get("changes") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_read", {"canvasId": canvas})
    if error: turn.say(f"I couldn't read Changes: {text}"); return
    summary = re.search(r"^(\S+ against .+? changed, .+?) \(", text, re.M)
    turn.say(f"Changes says: {summary[1]}." if summary else f"Changes says: {text}")


# ---- slice 4: Preview, a dev server in the workspace, relayed through the runner ----
# A tiny dev server with hot reload, standard library only (node, as a project's own would be): it serves shop/ and tells pages over a
# WebSocket (/__reload, its own minimal handshake) when shop/index.html changes, and they reload.

DEV_SERVER = r"""import { createServer } from 'node:http'
import { readFileSync, watchFile } from 'node:fs'
import { createHash } from 'node:crypto'
const port = Number(process.argv[2]), page = new URL('./index.html', import.meta.url)
const RELOAD = `<script>new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/__reload').onmessage = () => location.reload()</script>`
const sockets = new Set()
const server = createServer((req, res) => {
  if (req.url !== '/' && req.url !== '/index.html') { res.writeHead(404, { 'Content-Type': 'text/plain' }); return res.end('Not found') }
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' })
  res.end(readFileSync(page, 'utf8').replace('</body>', RELOAD + '</body>'))
})
server.on('upgrade', (req, socket) => {
  if (req.url !== '/__reload') return socket.destroy()
  const accept = createHash('sha1').update(req.headers['sec-websocket-key'] + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64')
  socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`)
  sockets.add(socket); socket.on('close', () => sockets.delete(socket)); socket.on('error', () => sockets.delete(socket))
})
watchFile(page, { interval: 100 }, () => { for (const s of sockets) s.write(Buffer.from([0x81, 6, ...Buffer.from('reload')])) })
server.listen(port, '127.0.0.1')
// started by the harness: it goes when the harness goes (the check's runner stops it), so nothing is left listening
const parent = process.ppid
setInterval(() => { if (process.ppid !== parent) process.exit(0) }, 500).unref()
"""

SHOP = """<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>Lumen shop</title>
<style>
body { margin: 0; background: #fbfaf7; color: #22211f; font: 14px/1.5 system-ui, sans-serif; padding: 20px; }
.top { display: flex; align-items: center; justify-content: space-between; margin-bottom: 16px; }
.brand { font-weight: 700; font-size: 16px; } .flag { font: 11px ui-monospace, monospace; padding: 1px 6px; border-radius: 4px; background: #e9e4fb; color: #4b3aa8; }
h1 { margin: 0 0 10px; font-size: 20px; }
.line { display: flex; justify-content: space-between; padding: 7px 0; border-bottom: 1px solid #ebe8e2; }
.tax { color: #3d3a8c; } .tot { font-weight: 700; border-bottom: 0; padding-top: 10px; }
button { margin-top: 12px; width: 100%; height: 40px; border: 0; border-radius: 8px; background: #1f2937; color: #fff; font-weight: 600; font-size: 14px; }
.fine { margin-top: 8px; font-size: 12px; color: #6d6a64; text-align: center; }
</style></head>
<body>
<div class="top"><span class="brand">Lumen shop</span><span class="flag" data-testid="flag">levyTax: off</span></div>
<h1>Checkout</h1>
<div class="line"><span>Desk lamp</span><span>$48.00</span></div>
<div class="line"><span>Cable kit × 2</span><span>$12.00</span></div>
<div class="line"><span>Subtotal</span><span>$60.00</span></div>
<div class="line tax" data-testid="tax"><span>Tax · Germany 19%</span><span>$11.40</span></div>
<div class="line tot"><span>Total</span><span>$71.40</span></div>
<button onclick="document.querySelector('h1').textContent = 'Paid'">Pay $71.40</button><div class="fine">Shipping to Berlin, Germany</div>
</body></html>
"""

@scenario("start-preview")
def start_preview(turn):
    """Writes the shop and its dev server, starts it on a free port in the workspace (as a child of this harness), and opens Preview."""
    turn.edit("shop/index.html", SHOP); turn.edit("shop/dev-server.mjs", DEV_SERVER)
    with socket.socket() as s: s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]
    subprocess.Popen(["node", "shop/dev-server.mjs", str(port)], cwd=turn.cwd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(200):                                    # until it listens (a signal, not a pause: at most 10 s)
        try: socket.create_connection(("127.0.0.1", port), timeout=1).close(); break
        except OSError: time.sleep(0.05)
    text, error = turn.tool("cowork_canvas_open", {"kind": "preview", "input": {"port": port}})
    if error: turn.say(f"I couldn't open the preview: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["preview"] = canvas
    turn.say(f"The shop's checkout is running on localhost:{port} in my workspace. Preview is beside the thread (canvas {canvas}).")

@scenario("edit-page")
def edit_page(turn):
    """Turns the Levy flag on in the page: the dev server tells the preview, which reloads by itself."""
    page = turn.read("shop/index.html")
    turn.edit("shop/index.html", page.replace("levyTax: off", "levyTax: on").replace("Tax · Germany 19%", "Tax · Levy, Germany 19%"))
    turn.say("The checkout uses Levy for tax now.")

@scenario("read-preview")
def read_preview(turn):
    """Reads Preview and says what CoWork read out."""
    canvas = turn.memory.get("preview") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_read", {"canvasId": canvas})
    if error: turn.say(f"I couldn't read the preview: {text}"); return
    line = re.search(r"^(localhost:\d+.*)$", text, re.M)
    turn.say(f"Preview says: {line[1]}" if line else f"Preview says: {text}")


@scenario("preview-act")
def preview_act(turn):
    """Uses Preview's actions as a shopper would: reads the checkout, clicks Pay, takes a screenshot; says what it saw."""
    canvas = turn.memory.get("preview") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    read, error = turn.tool("cowork_canvas_act", {"canvasId": canvas, "action": "read", "input": {}})
    if error: turn.say(f"I couldn't read the checkout: {read}"); return
    total = re.search(r"Total\s+(\$[\d.]+)", read)
    clicked, error = turn.tool("cowork_canvas_act", {"canvasId": canvas, "action": "click", "input": {"target": "Pay $71.40"}})
    if error: turn.say(f"I couldn't click Pay: {clicked}"); return
    paid = "\nPaid\n" in clicked
    shot, error = turn.tool("cowork_canvas_act", {"canvasId": canvas, "action": "screenshot", "input": {}})
    images = getattr(turn.mcp, "images", [])
    size = len(images[0]["data"]) * 3 // 4 if images else 0
    turn.say(f"Tried the checkout in the preview: its total is {total[1] if total else 'missing'}; clicking Pay {'shows Paid' if paid else 'changed nothing'}; "
             f"and its screenshot is {'a ' + format(size, ',') + ' byte PNG' if size else 'missing: ' + shot}.")


# ---- slice 5: a canvas service's kind, the Forge (examples/canvas-services/forge), and an action that asks ----
# forge-service shows pull requests from the stub forge (stub-forge.mjs), which starts with pull request 42 on lumen/checkout-app.

@scenario("open-pr")
def open_pr(turn):
    """Opens pull request 42 beside the thread: a canvas of the Forge's kind, whose state forge-service gives."""
    text, error = turn.tool("cowork_canvas_open", {"kind": "forge", "input": {"repo": "lumen/checkout-app", "number": 42}, "title": "PR 42"})
    if error: turn.say(f"I couldn't open pull request 42: {text}"); return
    canvas = int(re.search(r"canvas (\d+)", text)[1]); turn.memory["pr"] = canvas
    turn.say(f"Pull request 42 is beside the thread (canvas {canvas}).")

@scenario("merge-pr")
def merge_pr(turn):
    """Merges pull request 42 with cowork_canvas_act: merge asks whoever answers for the agent first, and the tool waits for the outcome."""
    canvas = turn.memory.get("pr") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    turn.say("Merging pull request 42 through the forge canvas. ")
    text, error = turn.tool("cowork_canvas_act", {"canvasId": canvas, "action": "merge", "input": {}})
    done = re.search(r"^Done: .*?\)\. (.*)$", text, re.S)
    turn.say(done[1] if done else f"It didn't merge: {text}" if error else text)

@scenario("comment-pr")
def comment_pr(turn):
    """Comments on pull request 42 with cowork_canvas_act (no ask): it waits while forge-service is away, and runs once it's back."""
    canvas = turn.memory.get("pr") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_act", {"canvasId": canvas, "action": "comment", "input": {"text": "Merged: Levy is live behind the levyTax flag."}})
    done = re.search(r"^Done: .*?\)\. (.*)$", text, re.S)
    turn.say(done[1] if done else f"It didn't comment: {text}" if error else text)

@scenario("read-pr")
def read_pr(turn):
    """Reads the pull request's canvas and says its status, as forge-service has it."""
    canvas = turn.memory.get("pr") or int((re.search(r"canvas (\d+)", turn.prompt) or [None, 1])[1])
    text, error = turn.tool("cowork_canvas_read", {"canvasId": canvas})
    if error: turn.say(f"I couldn't read the pull request: {text}"); return
    status = re.search(r'"status":"(\w+)"', text); version = re.search(r"version (\d+)", text)
    turn.say(f"Pull request 42 is {status[1] if status else 'unknown'}, says forge-service (version {version[1] if version else '?'}).")

# ---- cites: posts it used, by id, as cowork_read_channel says to write them (cites.mjs); the prompt names them: "posts 5, 8, 12" ----

def posts_named(turn):
    return re.search(r"posts (\d+(?:, \d+)*)", turn.prompt)[1].split(", ")

@scenario("cite")
def cite(turn):
    said, agreed, signed = posts_named(turn)
    turn.say(f"Finance calls the October cut-over HERON [post {said}]. Payments agreed to the date [post {agreed}], and the budget is signed off [post {signed}].")

@scenario("resolve-citing")
def resolve_citing(turn):
    said = posts_named(turn)[0]
    text, error = turn.tool("cowork_resolve_thread", {"title": "Finance calls the cut-over HERON", "summary": f"The October cut-over is HERON in finance's words [post {said}]."})
    if error: turn.say(f"I couldn't resolve it: {text}")


# ---- the ACP side ----

def main():
    sessions = {}; n = 0
    for line in sys.stdin:
        m = json.loads(line)
        if "method" not in m: continue                     # an answer to a request of ours; this agent asks nothing
        method, params = m["method"], m.get("params") or {}
        if method == "initialize":
            send({"jsonrpc": "2.0", "id": m["id"], "result": {"protocolVersion": 1, "agentCapabilities": {"loadSession": False, "mcpCapabilities": {"http": True}}}})
        elif method == "session/new":
            n += 1; sid = f"scripted-canvas-{os.getpid()}-{n}"
            cowork = next((s for s in params.get("mcpServers", []) if s.get("name") == "cowork" and s.get("url")), None)
            sessions[sid] = (params.get("cwd") or os.getcwd(), Mcp(cowork) if cowork else None, {})
            send({"jsonrpc": "2.0", "id": m["id"], "result": {"sessionId": sid}})
        elif method == "session/prompt":
            sid = params["sessionId"]; cwd, mcp, memory = sessions[sid]
            text = "".join(p.get("text", "") for p in params.get("prompt", []) if p.get("type") == "text")
            turn = Turn(sid, cwd, mcp, text, memory)
            name = (re.search(r"canvas:([a-z0-9-]+)", text) or [None, None])[1]
            if name in SCENARIOS: SCENARIOS[name](turn)
            else: turn.say(f"No such scenario: {name}. I know " + ", ".join(sorted(SCENARIOS)) + ".")
            send({"jsonrpc": "2.0", "id": m["id"], "result": {"stopReason": "end_turn"}})
        elif method == "session/cancel": pass
        elif "id" in m:
            send({"jsonrpc": "2.0", "id": m["id"], "error": {"code": -32601, "message": f"Method not found: {method}"}})

if __name__ == "__main__":
    main()
