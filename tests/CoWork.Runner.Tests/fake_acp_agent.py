#!/usr/bin/env python3
# A tiny fake ACP agent for automated tests only (the demo uses a real harness).
# prompt text containing PERMISSION makes it ask for permission and report the outcome; ECHO makes it echo the prompt.
# SERVE:<file> starts a program that listens on a port, in a session of its own (as OpenCode runs a dev server), and writes
# "<pid> <port>" of it to <file>; QUIT makes the harness exit by itself in the middle of the turn, as a crash would.
# It can close a harness session (ACP session/close, as OpenCode 2.4.1 says it can) unless FAKE_NO_CLOSE=1; CLOSED says which it closed.
# WAIT works until the runner sends session/cancel for its session, then says STOPPED and ends the prompt as cancelled.
# CLAUDE_READ replays the updates Claude Code's ACP adapter (@agentclientprotocol/claude-agent-acp 0.117.1) sent for one Read, as captured
# on 14 Dec 2026: a bare pending tool_call, an update with the detail, one with only _meta, then the completion, whose rawOutput is a string.
import json, subprocess, sys, time

PROGRAM = r"""
import os, socket, sys
s = socket.socket(); s.bind(("127.0.0.1", 0)); s.listen()
with open(sys.argv[1] + ".tmp", "w") as f: f.write(f"{os.getpid()} {s.getsockname()[1]}")
os.rename(sys.argv[1] + ".tmp", sys.argv[1])
while True:
    c, _ = s.accept(); c.close()
"""

def send(o): sys.stdout.write(json.dumps(o) + "\n"); sys.stdout.flush()
n = 0
pending = {}
loaded = set()
cwds = {}
mcps = {}
closed = []
for line in sys.stdin:
    m = json.loads(line)
    if "method" not in m:                      # a response to our request
        pending[m["id"]] = m; continue
    if m["method"] == "initialize":
        caps = {"loadSession": True}
        if __import__('os').environ.get("FAKE_MCP_HTTP") == "1": caps["mcpCapabilities"] = {"http": True}
        if __import__('os').environ.get("FAKE_NO_CLOSE") != "1": caps["sessionCapabilities"] = {"close": {}}
        send({"jsonrpc": "2.0", "id": m["id"], "result": {"protocolVersion": 1, "agentCapabilities": caps}})
    elif m["method"] == "session/load":
        sid = m["params"]["sessionId"]
        if sid.startswith("bad"):
            send({"jsonrpc": "2.0", "id": m["id"], "error": {"code": -32602, "message": "no such session"}})
        else:
            loaded.add(sid); cwds[sid] = m["params"].get("cwd")
            # a real harness replays the old conversation; the runner must not show it again
            send({"jsonrpc": "2.0", "method": "session/update", "params": {"sessionId": sid, "update": {"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "REPLAYED"}}}})
            send({"jsonrpc": "2.0", "id": m["id"], "result": {}})
    elif m["method"] == "session/close":
        closed.append(m["params"]["sessionId"])
        send({"jsonrpc": "2.0", "id": m["id"], "result": {}})
    elif m["method"] == "session/new":
        n += 1
        sid = f"s{n}-{__import__('os').getpid()}"; cwds[sid] = m["params"].get("cwd"); mcps[sid] = m["params"].get("mcpServers")
        send({"jsonrpc": "2.0", "id": m["id"], "result": {"sessionId": sid}})
    elif m["method"] == "session/prompt":
        sid = m["params"]["sessionId"]; text = m["params"]["prompt"][0]["text"]
        upd = lambda u: send({"jsonrpc": "2.0", "method": "session/update", "params": {"sessionId": sid, "update": u}})
        import os
        if "QUIT" in text: os._exit(1)
        if "WAIT" in text:                     # works until the runner cancels the session (ACP session/cancel), then ends the prompt as cancelled
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "WORKING "}})
            while True:
                m2 = json.loads(sys.stdin.readline())
                if m2.get("method") == "session/cancel" and m2["params"]["sessionId"] == sid: break
                if "method" not in m2: pending[m2.get("id")] = m2
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "STOPPED"}})
            send({"jsonrpc": "2.0", "id": m["id"], "result": {"stopReason": "cancelled"}})
            continue
        if "SERVE:" in text:
            ready = text.split("SERVE:")[1].split()[0]
            subprocess.Popen([sys.executable, "-I", "-c", PROGRAM, ready], start_new_session=True,
                             stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            while not os.path.exists(ready): time.sleep(0.01)
        if "WRITE:" in text:                   # WRITE:<name> writes a file in the session's folder
            name = text.split("WRITE:")[1].split()[0]
            open(os.path.join(cwds[sid], name), "w").write("written in " + sid + "\n")
        if "WHERE" in text:                    # where the session and the process are, and where the harness keeps its data
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "WHERE cwd=" + str(cwds.get(sid)) + " data=" + os.environ.get("XDG_DATA_HOME", "-") + " pid=" + str(os.getpid()) + ("LOADED" if sid in loaded else "")}})
        elif "ENV:" in text:                   # ENV:A,B: the values of those environment variables, as A=… B=…
            names = text.split("ENV:")[1].split()[0].split(",")
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": " ".join(n + "=" + os.environ.get(n, "-") for n in names)}})
        elif "CLOSED" in text:                 # the harness sessions closed so far
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "CLOSED[" + ",".join(closed) + "]"}})
        elif "MCPS" in text:                   # the MCP servers the session was given
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": json.dumps(mcps.get(sid))}})
        elif "CLAUDE_READ" in text:
            path = os.path.join(cwds[sid], "src/refunds.ts")
            upd({"_meta": {"claudeCode": {"toolName": "Read"}}, "toolCallId": "toolu_01ABC", "sessionUpdate": "tool_call", "name": "Read", "rawInput": {},
                 "status": "pending", "title": "Read File", "kind": "read", "content": [], "locations": []})
            upd({"_meta": {"claudeCode": {"toolName": "Read"}}, "toolCallId": "toolu_01ABC", "sessionUpdate": "tool_call_update",
                 "rawInput": {"file_path": path}, "title": "Read src/refunds.ts", "locations": [{"path": path, "line": 1}]})
            upd({"_meta": {"claudeCode": {"toolResponse": {"type": "text", "file": {"filePath": path, "content": "export function refundLine() {}\n", "numLines": 2,
                 "startLine": 1, "totalLines": 2}}, "toolName": "Read"}}, "toolCallId": "toolu_01ABC", "sessionUpdate": "tool_call_update"})
            upd({"_meta": {"claudeCode": {"toolName": "Read"}}, "toolCallId": "toolu_01ABC", "sessionUpdate": "tool_call_update", "status": "completed",
                 "rawOutput": "1\texport function refundLine() {}\n2\t",
                 "content": [{"type": "content", "content": {"type": "text", "text": "```\n1\texport function refundLine() {}\n```"}}]})
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "It is called refundLine."}})
        elif "ECHO" in text:
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "ECHO[" + text + "]" + ("LOADED:" + sid if sid in loaded else "")}})
        else:
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "Hello "}})
            upd({"sessionUpdate": "tool_call", "toolCallId": "t1", "title": "Read README.md", "kind": "read", "status": "in_progress"})
            upd({"sessionUpdate": "tool_call_update", "toolCallId": "t1", "status": "completed"})
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": "world"}})
        if "PERMISSION" in text:
            send({"jsonrpc": "2.0", "id": 900, "method": "session/request_permission", "params": {"sessionId": sid,
                  "toolCall": {"toolCallId": "t2", "title": "Run ls"},
                  "options": [{"optionId": "allow", "name": "Allow once", "kind": "allow_once"}, {"optionId": "deny", "name": "Deny", "kind": "reject_once"}]}})
            while 900 not in pending:
                m2 = json.loads(sys.stdin.readline()); pending[m2.get("id")] = m2
            out = pending[900]["result"]["outcome"]
            upd({"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": " outcome=" + json.dumps(out)}})
        send({"jsonrpc": "2.0", "id": m["id"], "result": {"stopReason": "end_turn"}})
