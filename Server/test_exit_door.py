"""Two-client TCP check: clues, both players inside, then door closure clear."""

import os
import select
import socket
import subprocess
import time
from pathlib import Path


PORT = int(os.environ.get("NOA_TEST_PORT", "7777"))
SERVER = Path(os.environ.get("NOA_TEST_SERVER", Path(__file__).parent / "x64/Release/GameServer.exe"))


class Peer:
    def __init__(self):
        self.socket = socket.create_connection(("127.0.0.1", PORT), timeout=2)
        self.buffer = b""
        self.messages = []

    def send(self, packet):
        self.socket.sendall((packet + "\n").encode("ascii"))

    def read(self, seconds=0.1):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            readable, _, _ = select.select([self.socket], [], [], min(0.05, deadline - time.monotonic()))
            if not readable:
                continue
            data = self.socket.recv(8192)
            if not data:
                raise AssertionError("server disconnected")
            self.buffer += data
            while b"\n" in self.buffer:
                packet, self.buffer = self.buffer.split(b"\n", 1)
                self.messages.append(packet.decode("ascii").strip())

    def wait(self, prefix, timeout=5):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            for index, packet in enumerate(self.messages):
                if packet == prefix or packet.startswith(prefix + "|"):
                    return self.messages.pop(index)
            self.read(0.05)
        raise AssertionError(f"missing {prefix}: {self.messages[-12:]}")

    def no_clear(self, seconds):
        self.read(seconds)
        assert "S_GAME_CLEAR" not in self.messages, self.messages[-12:]


def mask():
    edges = [0] * 25
    for z in range(5):
        for x in range(5):
            index = z * 5 + x
            if x < 4:
                edges[index] |= 1
                edges[index + 1] |= 2
            if z < 4:
                edges[index] |= 4
                edges[index + 5] |= 8
    edges[5] &= ~4
    edges[10] &= ~8
    return "".join(format(edge, "X") for edge in edges)


def main():
    process = subprocess.Popen([str(SERVER)], cwd=str(SERVER.parent),
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               creationflags=subprocess.CREATE_NO_WINDOW)
    peers = []
    try:
        for _ in range(30):
            try:
                peers = []
                peers.append(Peer())
                peers.append(Peer())
                break
            except OSError:
                for peer in peers:
                    peer.socket.close()
                peers = []
                time.sleep(0.1)
        assert len(peers) == 2, "server did not listen"
        for peer in peers:
            peer.wait("LOBBY")
        for player_id, peer in enumerate(peers, 1):
            peer.send(f"C_ROLE|{player_id - 1}")
            peer.send("C_READY|1")
        time.sleep(0.2)
        peers[0].send("C_START")
        seed = int(peers[0].wait("START").split("|")[1])
        peers[1].wait("START")
        for player_id, peer in enumerate(peers, 1):
            peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|5|5|0|0|2|4|4|1|0|0|4|0|0|4")
            peer.send(f"C_NAV_PAD|{player_id}|1|1|0|1")
            peer.send(f"C_NAV_PAD|{player_id}|2|3|0|1")
            peer.send(f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
            for item_id in range(1, 4):
                peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
            peer.send(f"C_NAV_CHUNK|{player_id}|0|{mask()}")
            peer.send(f"C_NAV_END|{player_id}")
        for peer in peers:
            peer.wait("S_NAV_READY")
        for player_id, peer in enumerate(peers, 1):
            peer.send(f"MOVE|{player_id}|1|0|1|0|0|0|0|1|0")
        time.sleep(0.2)
        code = f"{(seed % 10 + 7) % 10}{(seed // 10 + 14) % 10}{(seed // 100 + 21) % 10}"
        peers[0].send(f"C_PROP_USE|1|ExitDoor|1|1|{code}")
        peers[0].wait("S_PROP_DENIED|EXIT_CLUES")
        for item_id in range(1, 4):
            peers[0].send(f"C_ITEM_PICKUP|1|{item_id}|Clue")
            peers[0].wait(f"S_ITEM_PICKUP|{item_id}")
        peers[0].wait("S_CLUE_COUNT|3|3")
        peers[0].no_clear(0.8)
        peers[0].send(f"C_PROP_USE|1|ExitDoor|1|1|{code}")
        for peer in peers:
            peer.wait("S_PROP_STATE|ExitDoor|1|1|1")
        peers[0].no_clear(0.9)
        peers[0].send("C_PROP_USE|1|ExitDoor|1|0")
        peers[0].wait("S_PROP_DENIED|EXIT_PLAYERS")
        for player_id, peer in enumerate(peers, 1):
            peer.send(f"MOVE|{player_id}|3|0|1|0|0|0|0|1|0")
        time.sleep(0.2)
        peers[0].send("C_PROP_USE|1|ExitDoor|1|0")
        for peer in peers:
            peer.wait("S_PROP_STATE|ExitDoor|1|0|1")
            peer.wait("S_GAME_CLEAR", timeout=3)
        print("PASS: clues alone and door opening do not clear; both players inside and door closed do")
    finally:
        for peer in peers:
            peer.socket.close()
        process.terminate()
        try:
            process.wait(timeout=3)
        except subprocess.TimeoutExpired:
            process.kill()


if __name__ == "__main__":
    main()
