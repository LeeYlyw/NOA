"""Regression for lobby admission, correction, nonblocking send and lift safety."""
import socket
import subprocess
import tempfile
import time

from network_test_support import JOIN_CODE, PORT, TEST_SERVER, VERSION
from test_reconnect import Peer, peers, pump, upload


def raw_connection():
    client = socket.socket()
    client.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 1024)
    client.settimeout(3)
    client.connect(("127.0.0.1", PORT))
    return client


def read_line(client):
    line = bytearray()
    while not line.endswith(b"\n"):
        data = client.recv(1)
        if not data:
            return ""
        line += data
    return line.decode().strip()


def rejected_hello(version, code, expected):
    with raw_connection() as client:
        assert read_line(client) == f"S_HELLO_REQUIRED|{VERSION}"
        client.sendall(f"C_HELLO|{version}|{code}\n".encode())
        assert read_line(client) == expected


def move(peer, recipient, player_id, x, z):
    peer.send(f"MOVE|{player_id}|{x}|0|{z}|0|0|0|0|1|0")
    recipient.wait(f"MOVE|{player_id}|{x}|0|{z}")


def run():
    rejected_hello(VERSION - 1, JOIN_CODE, "ERROR|Protocol version mismatch")
    rejected_hello(VERSION + 1, JOIN_CODE, "ERROR|Protocol version mismatch")
    rejected_hello(VERSION, "WRONG", "ERROR|Invalid join code")
    candidates = [raw_connection() for _ in range(4)]
    try:
        for candidate in candidates:
            assert read_line(candidate) == f"S_HELLO_REQUIRED|{VERSION}"
        first = Peer()
        assert first.wait("ID") == "ID|1"
        first.heartbeat = True
        first.wait("LOBBY")
        pump(5.5)
        for candidate in candidates:
            assert candidate.recv(1) == b""
    finally:
        for candidate in candidates:
            candidate.close()
    print("PASS unauthenticated sockets take no seats; invalid codes/version rejected; handshake timeout", flush=True)

    idle = Peer()
    assert idle.wait("ID") == "ID|2"
    pump(16)
    assert idle.socket is None
    first.send("C_PING|42")
    first.wait("S_PONG|42")
    stats = first.wait("S_NET_STATS").split("|")
    assert len(stats) == 10 and all(float(field) >= 0 for field in stats[1:])
    print("PASS lobby heartbeat, idle slot expiry, RTT echo and server metrics", flush=True)

    with raw_connection() as slow:
        assert read_line(slow) == f"S_HELLO_REQUIRED|{VERSION}"
        slow.sendall(f"C_HELLO|{VERSION}|{JOIN_CODE}\n".encode())
        assert read_line(slow) == "ID|2"
        # Stop reading the second socket while the healthy peer keeps sending.
        for burst in range(20):
            first.socket.sendall(b"C_NAME|abcdefghijklmnop\n" * 500)
            pump(0.08)
        first.send("C_PING|43")
        first.wait("S_PONG|43", timeout=4)
        print("PASS healthy peer responded during slow-reader traffic", flush=True)
    pump(0.3)

    second = Peer()
    assert second.wait("ID") == "ID|2"
    second.heartbeat = True
    for i, peer in enumerate((first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{i}")
        peer.send("C_READY|1")
    pump(0.3)
    first.send("C_START")
    for i, peer in enumerate((first, second), 1):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]
        original = peer.send
        def send(packet, original=original, i=i):
            if packet.startswith("C_NAV_END|"):
                original(f"C_NAV_PROP|{i}|Lever|1|0|0|0|8")
                original(f"C_NAV_PROP|{i}|EmergencyExit|1|0|2|0|5.1")
            original(packet)
        peer.send = send
        upload(peer, i, seed)
        peer.send = original
    for peer in (first, second):
        peer.wait("S_NAV_READY")

    move(first, second, 1, 0, 8)
    move(second, first, 2, 0, 7)
    first.send("MOVE|1|30|0|8|0|0|0|0|1|0")
    correction = first.wait("S_MOVE_CORRECT").split("|")
    assert [float(item) for item in correction[1:]] == [0, 0, 8]
    move(first, second, 1, 0.2, 8)
    print("PASS rejected movement returns authoritative position and movement resumes", flush=True)

    first.send("C_PROP_USE|1|Lever|1|1")
    first.wait("S_PROP_STATE|Lever|1|1|1")
    second.wait("S_PROP_STATE|Lever|1|1|1")
    pump(0.65)
    assert "S_PROP_STATE|Lever|1|0|0" not in first.messages
    first.wait("S_PROP_STATE|Lever|1|0|0")
    second.wait("S_PROP_STATE|Lever|1|0|0")
    first.send("C_PROP_USE|1|Lever|1|1")
    first.wait("S_PROP_STATE|Lever|1|1|1")
    pump(0.3)
    move(second, first, 2, 3, 8)
    first.send("C_PROP_USE|1|Lever|1|0")
    first.wait("S_PROP_STATE|Lever|1|1|0")
    second.wait("S_PROP_STATE|Lever|1|1|0")
    pump(1.4)
    assert "S_PROP_STATE|Lever|1|0|0" not in first.messages
    move(second, first, 2, 0, 7)
    first.wait("S_PROP_STATE|Lever|1|0|0")
    print("PASS lever tolerates latency and waits for occupied lift to clear", flush=True)


if __name__ == "__main__":
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", PORT))
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log,
                                  creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            time.sleep(0.5)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
