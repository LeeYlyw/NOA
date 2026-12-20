"""Protocol smoke test for the server-owned monster navigation path.

Run after building Server/x64/Release/GameServer.exe. It starts a local server,
simulates two clients, and checks map agreement plus wall-aware damage.
"""

import select
import socket
import subprocess
import sys
import time
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from network_test_support import PORT, TEST_SERVER, authenticate_if_requested


SERVER = TEST_SERVER


def send(sock, text):
    sock.sendall((text + "\n").encode("ascii"))


def read_until(sockets, predicate, timeout=8):
    deadline = time.monotonic() + timeout
    buffers = {sock: "" for sock in sockets}
    seen = []
    while time.monotonic() < deadline:
        readable, _, _ = select.select(sockets, [], [], 0.1)
        for sock in readable:
            data = sock.recv(8192)
            if not data:
                raise AssertionError("server disconnected")
            buffers[sock] += data.decode("ascii")
            while "\n" in buffers[sock]:
                line, buffers[sock] = buffers[sock].split("\n", 1)
                authenticate_if_requested(sock, line)
                seen.append(line)
                if predicate(line):
                    return line, seen
    raise AssertionError(f"timed out; recent packets: {seen[-10:]}")


def make_mask():
    width = height = 5
    edges = [0] * (width * height)
    for z in range(height):
        for x in range(width):
            index = z * width + x
            if x + 1 < width:
                edges[index] |= 1
                edges[index + 1] |= 2
            if z + 1 < height:
                edges[index] |= 4
                edges[index + width] |= 8
    # A wall separates the vision monster (0, 4) from player (0, 2).
    near = width  # (0, 1)
    far = width * 2  # (0, 2)
    edges[near] &= ~4
    edges[far] &= ~8
    return "".join("0123456789ABCDEF"[edge] for edge in edges)


def main():
    if not SERVER.exists():
        raise SystemExit(f"Build the release server first: {SERVER}")
    process = subprocess.Popen(
        [str(SERVER)], cwd=str(SERVER.parent),
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW,
    )
    sockets = []
    real_map = "--real-map" in sys.argv
    try:
        for _ in range(2):
            last_error = None
            for _ in range(30):
                try:
                    sock = socket.create_connection(("127.0.0.1", PORT), timeout=1)
                    break
                except OSError as error:
                    last_error = error
                    time.sleep(0.1)
            else:
                details = process.stdout.read().decode("utf-8", errors="replace") if process.poll() is not None else "server still running"
                raise AssertionError(f"server did not listen: {last_error}; {details}")
            sockets.append(sock)
        read_until(sockets, lambda line: line.startswith("ID|2"))
        no_explorer = "--no-explorer" in sys.argv
        send(sockets[0], "C_ROLE|3" if no_explorer else "C_ROLE|1")
        send(sockets[1], "C_ROLE|2")
        time.sleep(0.1)
        send(sockets[0], "C_READY|1")
        send(sockets[1], "C_READY|1")
        time.sleep(0.1)
        send(sockets[0], "C_START")
        start, _ = read_until(sockets, lambda line: line.startswith("START|"))
        seed = start.split("|")[1]
        if "--map-failure" in sys.argv:
            send(sockets[0], "C_NAV_FAIL|1")
            for sock in sockets:
                read_until([sock], lambda line: line == "S_NAV_ERROR|Map generation failed on Player 1", 2)
            print("PASS: map generation failure reaches both clients immediately")
            return
        if real_map:
            fixture = Path(__file__).resolve().parents[2] / "Library" / "CodexNavigationFixture.txt"
            header, mask = fixture.read_text(encoding="utf-8").splitlines()[:2]
            spawn_fields = header.split("|")
            first_spawn_x, first_spawn_z = float(spawn_fields[9]), float(spawn_fields[11])
        else:
            mask = make_mask()
            header = f"{seed}|5|5|0|0|2|4|4|1|0|0|4|0|0|4"
        for player_id, sock in enumerate(sockets, start=1):
            send(sock, f"C_NAV_BEGIN|{player_id}|{header}")
            for item_id in range(1, 4):
                item_type = "Heal" if "--item-mismatch" in sys.argv and player_id == 2 and item_id == 1 else "Clue"
                send(sock, f"C_NAV_ITEM|{player_id}|{item_id}|{item_type}|0|0.85|2")
            for sequence, offset in enumerate(range(0, len(mask), 1000)):
                send(sock, f"C_NAV_CHUNK|{player_id}|{sequence}|{mask[offset:offset + 1000]}")
            send(sock, f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
            send(sock, f"C_NAV_END|{player_id}")
        if "--item-mismatch" in sys.argv:
            for sock in sockets:
                read_until([sock], lambda line: line == "S_NAV_ERROR|Map or item layout differs between clients", 2)
            print("PASS: mismatched item manifests reject the map")
            return
        read_until(sockets, lambda line: line == "S_NAV_READY")
        if real_map:
            read_until(
                sockets,
                lambda line: line.startswith("S_MONSTER_STATE|1|Vision|")
                and (abs(float(line.split("|")[4]) - first_spawn_x) > 0.2
                     or abs(float(line.split("|")[6]) - first_spawn_z) > 0.2),
                8,
            )
            print("PASS: real Unity map accepted by server; server-driven patrol moved monster")
            return
        send(sockets[0], "MOVE|1|0|0|2|0|0|0|0|1|0")
        send(sockets[0], "C_ITEM_PICKUP|1|3|Clue")
        read_until(sockets, lambda line: line == "S_ITEM_PICKUP_DENIED|3", 2)
        send(sockets[0], "C_ITEM_PICKUP|1|1|Heal")
        read_until(sockets, lambda line: line == "S_ITEM_PICKUP_DENIED|1", 2)
        send(sockets[0], "MOVE|1|4|0|4|0|0|0|0|1|0")
        send(sockets[0], "C_ITEM_PICKUP|1|1|Clue")
        read_until(sockets, lambda line: line == "S_ITEM_PICKUP_DENIED|1", 2)
        send(sockets[0], "MOVE|1|0|0|2|0|0|0|0|1|0")
        send(sockets[0], "C_ITEM_PICKUP|1|1|Clue")
        read_until(sockets, lambda line: line.startswith("S_ITEM_PICKUP|1|1|Clue|"), 2)
        if no_explorer:
            send(sockets[1], "MOVE|2|0|0|2|0|0|0|0|1|0")
            send(sockets[1], "C_ITEM_PICKUP|2|2|Clue")
            read_until(sockets, lambda line: line.startswith("S_ITEM_PICKUP|2|2|Clue|2"), 2)
            print("PASS: Runner and Healer start without Explorer and both collect clues")
            return
        send(sockets[0], "C_NOISE|1|0|0|2|4")
        read_until(
            sockets,
            lambda line: line.startswith("S_MONSTER_STATE|2|Sound|Investigate|")
            and float(line.split("|")[4]) > 0.2,
            3,
        )
        # Across the blocked edge, the server must not apply melee damage.
        try:
            line, _ = read_until(sockets, lambda item: item.startswith("S_PLAYER_DAMAGE|1|"), 0.7)
            raise AssertionError(f"attack passed through wall: {line}")
        except AssertionError as error:
            if "timed out" not in str(error):
                raise
        monster_state, _ = read_until(
            sockets, lambda line: line.startswith("S_MONSTER_STATE|1|Vision|"), 2
        )
        state_parts = monster_state.split("|")
        send(sockets[0], f"MOVE|1|{state_parts[4]}|0|{state_parts[6]}|0|0|0|0|1|0")
        attack, preceding = read_until(
            sockets,
            lambda line: line.startswith("S_MONSTER_STATE|1|Vision|Attack|")
            and line.split("|")[10] == "1",
            3,
        )
        assert not any(line.startswith("S_PLAYER_DAMAGE|1|") for line in preceding), (
            f"damage arrived before attack windup: {preceding[-10:]}"
        )
        swing_started_at = time.monotonic()
        read_until(sockets, lambda line: line.startswith("S_PLAYER_DAMAGE|1|"), 3)
        impact_delay = time.monotonic() - swing_started_at
        assert 0.4 <= impact_delay <= 1.1, (
            f"monster impact timing outside visible strike window: {impact_delay:.2f}s"
        )
        read_until(
            sockets,
            lambda line: line.startswith("S_MONSTER_STATE|1|Vision|Attack|")
            and line.split("|")[10] == "1"
            and line.split("|")[11] == "2",
            2,
        )
        second_swing_delay = time.monotonic() - swing_started_at
        assert 1.3 <= second_swing_delay <= 2.0, (
            f"monster attack interval became too slow: {second_swing_delay:.2f}s"
        )
        # One cast must heal the wounded teammate and acknowledge the healer.
        send(sockets[1], "MOVE|2|0|0|2|0|0|0|0|1|0")
        send(sockets[1], "C_PLAYER_HEAL|2")
        result, seen = read_until(
            sockets, lambda line: line == "S_PLAYER_HEAL_RESULT|2|1", 3
        )
        assert any(line.startswith("S_PLAYER_HP|1|") for line in seen), seen[-10:]
        send(sockets[1], "C_PLAYER_HEAL|2")
        read_until(sockets, lambda line: line == "S_PLAYER_HEAL_RESULT|2|0", 3)
        print("PASS: map, monster windup/damage, healer acknowledgement and cooldown")
    finally:
        for sock in sockets:
            sock.close()
        process.terminate()
        try:
            process.wait(timeout=3)
        except subprocess.TimeoutExpired:
            process.kill()


if __name__ == "__main__":
    main()
