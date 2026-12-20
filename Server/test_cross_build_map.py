"""Compare real Editor and Windows player map uploads for a reported seed."""
import collections
import os
import socket
import subprocess
from pathlib import Path

from network_test_support import JOIN_CODE, PORT, VERSION
from test_melee_chase import check
from test_network_stability import rejected_hello
from test_reconnect import Peer, pump


ROOT = Path(__file__).resolve().parents[1]
DIR = Path(os.environ.get("NOA_TEST_MAP_DIR", ROOT / "Library" / "CrossBuildMapTest"))
PLAYER = Path(os.environ.get("NOA_TEST_PLAYER", ROOT / "Builds" / "WindowsClient" / "NOA.exe"))
SEED = 808039


def capture_player():
    # Use a separate loopback port and a hidden, graphics/audio-disabled player.
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", PORT + 1))
        listener.listen()
        listener.settimeout(30)
        log = DIR / "WindowsPlayer.log"
        player = subprocess.Popen([
            str(PLAYER),
            "-batchmode", "-nographics", "-noaudio", "-mapProbe",
            "-serverIP", "127.0.0.1", "-serverPort", str(PORT + 1),
            "-joinCode", "NOATEST2", "-logFile", str(log),
        ], creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            client, _ = listener.accept()
            with client:
                client.settimeout(60)
                with client.makefile("r", encoding="utf-8") as reader:
                    client.sendall(f"S_HELLO_REQUIRED|{VERSION}\n".encode())
                    assert reader.readline().strip() == f"C_HELLO|{VERSION}|NOATEST2"
                    client.sendall(f"ID|2\nSTART|{SEED}|2|0|2\n".encode())
                    packets = []
                    for line in reader:
                        line = line.strip()
                        if line.startswith("C_PING|"):
                            client.sendall(("S_PONG|" + line.split("|", 1)[1] + "\n").encode())
                        if line.startswith("C_NAV_"):
                            packets.append(line)
                            if line.startswith("C_NAV_FAIL|"):
                                raise RuntimeError(line)
                            if line.startswith("C_NAV_END|"):
                                (DIR / "player.txt").write_text("\n".join(packets) + "\n", encoding="utf-8")
                                return packets
                    raise RuntimeError("Windows player disconnected before uploading the map")
        finally:
            if player.poll() is None:
                player.terminate()
            player.wait(timeout=10)


def normalized(lines):
    return collections.Counter("|".join([parts[0], *parts[2:]])
                               for line in lines for parts in [line.split("|")])


def replay(editor, player):
    rejected_hello(VERSION - 1, JOIN_CODE, "ERROR|Protocol version mismatch")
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
        peer.wait("START")
    for player_id, (peer, packets) in enumerate(zip((first, second), (editor, player)), 1):
        for packet in packets:
            parts = packet.split("|")
            peer.send("|".join([parts[0], str(player_id), *parts[2:]]))
    for peer in (first, second):
        peer.wait("S_NAV_READY", timeout=8)
    print(f"PASS seed {SEED}: production C++ server accepted both actual navigation uploads", flush=True)


if __name__ == "__main__":
    editor = (DIR / "editor" / f"{SEED}.txt").read_text(encoding="utf-8-sig").splitlines()
    player = capture_player()
    left, right = normalized(editor), normalized(player)
    print(f"Editor packets={len(editor)}, Windows player packets={len(player)}", flush=True)
    for label, differences in (("Editor only", left - right), ("Player only", right - left)):
        print(f"{label}: {sum(differences.values())} differing packets", flush=True)
        for packet in list(differences)[:4]:
            # Show the location/category of a grid difference without dumping its mask.
            print(f"  {packet[:180]}", flush=True)
    check(lambda: replay(editor, player))
