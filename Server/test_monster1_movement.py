"""Check that server-owned monster 1 sends movement to two local peers."""
import pathlib
import socket
import subprocess
import tempfile
import time

from test_reconnect import Peer, peers, pump, upload


def run():
    group = [Peer(), Peer()]
    for index, peer in enumerate(group):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{index}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    group[0].send("C_START")
    for peer in group:
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]
    for index, peer in enumerate(group, 1):
        upload(peer, index, seed)
    for peer in group:
        peer.wait("S_NAV_READY")
    # Keep players away while the server chooses a patrol destination.
    pump(8)
    positions = []
    for peer in group:
        states = [line for line in peer.messages if line.startswith("S_MONSTER_STATE|1|Vision|")]
        positions.append({tuple(line.split("|")[4:7]) for line in states})
    assert len(positions[0] & positions[1]) >= 2, positions
    print("PASS monster 1 server patrol sent different positions to both peers", flush=True)


if __name__ == "__main__":
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 7777))
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(pathlib.Path(__file__).with_name("GameServer.exe"))],
                                  stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            time.sleep(0.5)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
