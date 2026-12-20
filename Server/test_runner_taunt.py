"""Real TCP regression: monster 2 redirects its next spell to a taunting runner."""
import time

from test_reconnect import Peer, peers, pump


def open_grid_mask(width):
    edges = [0] * (width * width)
    for z in range(width):
        for x in range(width):
            cell = z * width + x
            if x + 1 < width:
                edges[cell] |= 1
                edges[cell + 1] |= 2
            if z + 1 < width:
                edges[cell] |= 4
                edges[cell + width] |= 8
    return "".join(format(edge, "X") for edge in edges)


def wait_for_spell(peer, target_x, target_z, minimum_sequence=0, timeout=5):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        pump(0.05)
        for packet in peer.messages:
            if not packet.startswith("S_MONSTER_STATE|2|Sound|Attack|"):
                continue
            parts = packet.split("|")
            sequence = int(parts[11])
            if sequence <= minimum_sequence:
                continue
            if abs(float(parts[12]) - target_x) < 0.2 and abs(float(parts[14]) - target_z) < 0.2:
                return sequence
    raise AssertionError(f"Monster 2 did not target ({target_x}, {target_z}): {peer.messages[-12:]}")


def run():
    runner, teammate = Peer(), Peer()
    try:
        runner.wait("LOBBY")
        teammate.wait("LOBBY")
        runner.send("C_ROLE|3")
        teammate.send("C_ROLE|0")
        runner.send("C_READY|1")
        teammate.send("C_READY|1")
        pump(0.2)
        runner.send("C_START")
        for peer in (runner, teammate):
            peer.wait("S_SESSION")
            seed = peer.wait("START").split("|")[1]
            peer.heartbeat = True

        mask = open_grid_mask(10)
        for player_id, peer in enumerate((runner, teammate), 1):
            # Monster 2 starts facing west. The teammate is west; the runner is
            # north, beyond its ordinary 90-degree field of view.
            peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|10|10|0|0|2|8|8|1|18|0|18|8|0|8")
            for item_id in range(1, 4):
                peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|2|0.85|2")
            peer.send(f"C_NAV_CHUNK|{player_id}|0|{mask}")
            peer.send(f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
            peer.send(f"C_NAV_END|{player_id}")
        runner.wait("S_NAV_READY")
        teammate.wait("S_NAV_READY")
        runner.send("MOVE|1|8|0|14|0|0|0|0|1|0")
        teammate.send("MOVE|2|4|0|8|0|0|0|0|1|0")
        old_sequence = wait_for_spell(runner, 4, 8, timeout=6)

        runner.send("C_RUNNER_TAUNT|1")
        runner.wait("S_RUNNER_TAUNT|1")
        wait_for_spell(runner, 8, 14, minimum_sequence=old_sequence, timeout=5)
        print("PASS monster 2 redirected its next spell to the taunting runner", flush=True)
    finally:
        for peer in peers:
            peer.close()


if __name__ == "__main__":
    run()
