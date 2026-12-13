#!/usr/bin/env python3
# A harness for tests only: it starts a program of its own that listens on a port (as an agent starts a dev server in its
# workspace), then waits for its input to end.
#   argv[1]  a file to write "<pid> <port>" of the program it started, once that program listens
#   argv[2]  how the program is started:
#              inherits   it shares the harness's stdout and stderr (what subprocess.Popen does by default)
#              detached   its stdio goes to /dev/null
#              stubborn   like detached, and it ignores SIGTERM
#   argv[3]  "exits" (the harness exits when its input ends, as most do) or "stays" (it ignores that and keeps running)
import os, subprocess, sys

ready, how, on_eof = sys.argv[1], sys.argv[2], sys.argv[3]

PROGRAM = r"""
import os, signal, socket, sys
if sys.argv[2] == "stubborn": signal.signal(signal.SIGTERM, signal.SIG_IGN)
s = socket.socket(); s.bind(("127.0.0.1", 0)); s.listen()
tmp = sys.argv[1] + ".tmp"
with open(tmp, "w") as f: f.write(f"{os.getpid()} {s.getsockname()[1]}")
os.rename(tmp, sys.argv[1])
while True:
    c, _ = s.accept(); c.close()
"""

quiet = {} if how == "inherits" else {"stdin": subprocess.DEVNULL, "stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
subprocess.Popen([sys.executable, "-I", "-c", PROGRAM, ready, how], **quiet)

for _ in sys.stdin: pass
if on_eof == "stays":
    import signal
    signal.pause()
