"""Verify a slower client can complete map upload after the former 30-second deadline."""
import subprocess
import tempfile

from network_test_support import TEST_SERVER
from test_reconnect import Peer, peers, pump, upload


def run():
    first, second = Peer(), Peer()
    for role, peer in enumerate((first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{role}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    first.send("C_START")
    for peer in (first, second):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]
    upload(first, 1, seed)
    pump(32)
    assert not any(packet.startswith("S_NAV_ERROR|") for peer in peers for packet in peer.messages)
    upload(second, 2, seed)
    for peer in (first, second):
        peer.wait("S_NAV_READY")
    print("PASS delayed second map upload succeeds after 32 seconds", flush=True)


if __name__ == "__main__":
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log)
        try:
            pump(0.4)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
