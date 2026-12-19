"""Verify UTF-8 lobby names and peer updates using the Release server."""
import socket
import subprocess
import tempfile
import time

from test_reconnect import Peer, peers, pump
from network_test_support import PORT, TEST_SERVER


def run():
    first, second = Peer(), Peer()
    first.wait("LOBBY")
    second.wait("LOBBY")
    name = "가나다라마바사아자차카타파하나다"
    first.send("C_NAME|" + name + "초과")
    for peer in (first, second):
        peer.wait("S_NAMES|" + name + "|")
    second.send("C_NAME|동료")
    for peer in (first, second):
        peer.wait("S_NAMES|" + name + "|동료")
    first.close()
    second.wait("S_NAMES||동료")
    print("PASS UTF-8 16-character names, shared names and disconnect", flush=True)


if __name__ == "__main__":
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", PORT))
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)],
                                  stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            time.sleep(0.5)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
