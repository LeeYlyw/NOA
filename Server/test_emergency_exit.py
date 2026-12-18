"""TCP regression: interior-only exit, occupancy protection and automatic closing."""
import pathlib
import socket
import subprocess
import tempfile
import time
from test_reconnect import Peer, peers, pump, upload


def run():
    first, second = Peer(), Peer()
    for i, peer in enumerate((first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{i}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    first.send("C_START")
    for i, peer in enumerate((first, second), 1):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]
        original = peer.send
        def send(packet, original=original, i=i):
            if packet.startswith("C_NAV_END|"):
                original(f"C_NAV_PROP|{i}|EmergencyExit|1|0|2|0|1")
            original(packet)
        peer.send = send
        upload(peer, i, seed)
    first.wait("S_NAV_READY")
    second.wait("S_NAV_READY")
    first.send("MOVE|1|1|0|1|0|0|0|0|1|0")
    second.send("MOVE|2|3|0|1|0|0|0|0|1|0")
    second.send("C_PROP_USE|2|EmergencyExit|1|1")
    pump(0.3)
    assert not any(m.startswith("S_PROP_STATE|EmergencyExit|1|1|") for m in first.messages)
    first.send("C_PROP_USE|1|EmergencyExit|1|1")
    first.wait("S_PROP_STATE|EmergencyExit|1|1|0")
    second.wait("S_PROP_STATE|EmergencyExit|1|1|0")
    pump(10.5)
    assert not any(m.startswith("S_PROP_STATE|EmergencyExit|1|0|") for m in first.messages)
    first.send("MOVE|1|0|0|1|0|0|0|0|1|0")
    second.send("MOVE|2|0|0|1|0|0|0|0|1|0")
    first.wait("S_PROP_STATE|EmergencyExit|1|0|0")
    print("PASS exterior rejected, interior opened, occupied passage held open, empty passage closed")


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
