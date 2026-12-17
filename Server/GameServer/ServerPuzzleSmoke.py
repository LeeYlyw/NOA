"""Check the three server-owned cooperative puzzle rounds with two TCP clients."""

import socket
import subprocess
import sys
import time

from ServerNavigationSmoke import SERVER, make_mask, read_until, send


def details(code):
    return code // 12, (code // 3) % 4, code % 3


def main():
    four_players = "--four-players" in sys.argv
    player_count = 4 if four_players else 2
    blue_id, orange_id = (3, 4) if four_players else (1, 2)
    process = subprocess.Popen(
        [str(SERVER)], cwd=str(SERVER.parent), stdout=subprocess.DEVNULL,
        stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW,
    )
    sockets = []
    try:
        for _ in range(player_count):
            for attempt in range(30):
                try:
                    sockets.append(socket.create_connection(("127.0.0.1", 7777), timeout=1))
                    break
                except OSError:
                    if attempt == 29:
                        raise
                    time.sleep(0.1)
        read_until(sockets, lambda line: line == f"ID|{player_count}")
        for player_id, sock in enumerate(sockets, start=1):
            send(sock, f"C_ROLE|{player_id - 1}")
        time.sleep(0.1)
        for sock in sockets:
            send(sock, "C_READY|1")
        time.sleep(0.1)
        send(sockets[0], "C_START")
        start, _ = read_until(sockets, lambda line: line.startswith("START|"))
        header = f"{start.split('|')[1]}|5|5|0|0|2|4|4|1|0|0|4|0|0|4"
        for player_id, sock in enumerate(sockets, start=1):
            send(sock, f"C_NAV_BEGIN|{player_id}|{header}")
            send(sock, f"C_NAV_PAD|{player_id}|1|1|0|1")
            send(sock, f"C_NAV_PAD|{player_id}|2|3|0|1")
            send(sock, f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
            for item_id in range(1, 4):
                send(sock, f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
            send(sock, f"C_NAV_CHUNK|{player_id}|0|{make_mask()}")
            send(sock, f"C_NAV_END|{player_id}")
        read_until(sockets, lambda line: line == "S_NAV_READY")
        send(sockets[blue_id - 1], f"MOVE|{blue_id}|1|0|1|0|0|0|0|1|0")
        send(sockets[orange_id - 1], f"MOVE|{orange_id}|3|0|1|0|0|0|0|1|0")
        time.sleep(0.1)
        send(sockets[blue_id - 1], f"C_PUZZLE_PAD|{blue_id}|1|1")
        send(sockets[orange_id - 1], f"C_PUZZLE_PAD|{orange_id}|2|1")
        for attempt, round_number in enumerate((1, 2, 1, 2, 3)):
            clue, seen = read_until([sockets[blue_id - 1]], lambda line: line.startswith(f"S_PUZZLE_CLUE|{round_number}|"))
            if attempt == 0:
                assert f"S_PUZZLE_PADS|{blue_id}|{orange_id}" in seen, seen[-10:]
            if attempt == 2:
                assert "S_PUZZLE_WRONG" in seen, "wrong answer did not reset the puzzle"
            options, _ = read_until([sockets[orange_id - 1]], lambda line: line.startswith(f"S_PUZZLE_CHOICES|{round_number}|"))
            answer = int(clue.split("|")[2])
            choices = [int(value) for value in options.split("|")[2:]]
            assert len(choices) == len(set(choices)) == 4 and answer in choices
            shape, color, mark = details(answer)
            if round_number == 1:
                assert {details(code)[0] for code in choices} == set(range(4))
                assert {details(code)[1] for code in choices} == set(range(4))
                assert len({details(code)[:2] for code in choices}) == 4
            elif round_number == 2:
                assert {details(code)[:2] for code in choices} == {
                    (shape, color), ((shape + 1) % 4, color),
                    (shape, (color + 1) % 4), ((shape + 1) % 4, (color + 1) % 4),
                }
                assert {details(code)[2] for code in choices} == set(range(3))
            else:
                assert all(sum(a != b for a, b in zip(details(code), details(answer))) == 1
                           for code in choices if code != answer)
            if attempt == 1:
                wrong = next(index for index, code in enumerate(choices) if code != answer)
                send(sockets[orange_id - 1], f"C_PUZZLE_CHOOSE|{orange_id}|{wrong}")
            else:
                if attempt == 2:
                    time.sleep(1.6)
                send(sockets[orange_id - 1], f"C_PUZZLE_CHOOSE|{orange_id}|{choices.index(answer)}")
        read_until(sockets, lambda line: line == "S_PUZZLE_SOLVED")
        if "--complete-clues" in sys.argv:
            for item_id in range(1, 4):
                send(sockets[0], f"C_ITEM_PICKUP|1|{item_id}|Clue")
            read_until([sockets[0]], lambda line: line == "S_CLUE_COUNT|3|3")
            seed = int(start.split('|')[1])
            code = f"{(seed % 10 + 7) % 10}{(seed // 10 + 14) % 10}{(seed // 100 + 21) % 10}"
            send(sockets[0], f"C_PROP_USE|1|ExitDoor|1|1|{code}")
            read_until([sockets[0]], lambda line: line == "S_PROP_STATE|ExitDoor|1|1|1")
            time.sleep(0.7)
            for player_id, sock in enumerate(sockets, start=1):
                send(sock, f"MOVE|{player_id}|3|0|1|0|0|0|0|1|0")
            time.sleep(0.2)
            send(sockets[0], "C_PROP_USE|1|ExitDoor|1|0")
            read_until([sockets[0]], lambda line: line == "S_PROP_STATE|ExitDoor|1|0|1")
            for sock in sockets:
                read_until([sock], lambda line: line == "S_GAME_CLEAR", 2)
            print("PASS: clues and team exit closure clear the match")
            return
        print(f"PASS: players {blue_id}/{orange_id} own pads; wrong answer resets; three rounds solve with {player_count} clients")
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
