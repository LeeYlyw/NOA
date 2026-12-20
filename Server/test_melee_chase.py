"""Exercise the melee windup and close awareness through the production TCP server."""
import math
import subprocess
import tempfile

from network_test_support import TEST_SERVER
from test_reconnect import Peer, peers, pump
from test_runner_taunt import open_grid_mask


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

    # Open, 25 m square: monster 3 is isolated from the two other spawns.
    size = 25
    mask = "".join(format((1 if x < size - 1 else 0) | (2 if x else 0) |
                          (4 if z < size - 1 else 0) | (8 if z else 0), "X")
                   for z in range(size) for x in range(size))
    for player_id, peer in enumerate((first, second), 1):
        peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|{size}|{size}|0|0|1|0|0|0|2|0|2|2|0|22|15|0|12")
        for item_id in range(1, 4):
            peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
        peer.send(f"C_NAV_CHUNK|{player_id}|0|{mask}")
        peer.send(f"C_NAV_END|{player_id}")
    for peer in (first, second):
        peer.wait("S_NAV_READY")

    # Monster 3 starts facing south. Approach from behind at 3.5 m,
    # outside the previous 2.5 m omnidirectional awareness range.
    first.send("MOVE|1|15|0|15.5|0|0|0|0|1|0")
    second.send("MOVE|2|24|0|24|0|0|0|0|1|0")
    first.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=1)
    attack = first.wait("S_MONSTER_STATE|3|Vision|Attack", timeout=2).split("|")
    other = second.wait("S_MONSTER_STATE|3|Vision|Attack", timeout=2).split("|")
    assert attack == other, (attack, other)
    assert 0 < float(attack[15]) <= 0.35, attack

    # Walk away during the windup. A moving attack can still reach the player.
    first.send("MOVE|1|15|0|16.15|0|3|0|0|1|0")
    first.wait("S_PLAYER_DAMAGE|1|10|3", timeout=1)
    second.wait("S_PLAYER_DAMAGE|1|10|3", timeout=1)
    states = [packet.split("|") for packet in first.messages
              if packet.startswith("S_MONSTER_STATE|3|Vision|Attack|")]
    assert any(s[9] == "1" and math.dist((float(s[4]), float(s[6])),
                                         (float(attack[4]), float(attack[6]))) > 0.05
               for s in states), (attack, states)

    # Leave melee range after impact. Recovery is 0.35 s, and the monster
    # must resume chasing before the old 1.35 s attack lock would expire.
    first.send("MOVE|1|15|0|17.5|0|3|0|0|1|0")
    first.messages = [m for m in first.messages if not m.startswith("S_MONSTER_STATE|3|")]
    first.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=0.8)
    print("PASS rear proximity detection, moving melee strike, shared damage, short recovery", flush=True)


def run_locked_route():
    runner, teammate = Peer(), Peer()
    for role, peer in zip((3, 0), (runner, teammate)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{role}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    runner.send("C_START")
    for peer in (runner, teammate):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]

    # A coarse cell containing a locked door: the runner's taunt can select
    # the target, but the monster cannot physically cross that door.
    for player_id, peer in enumerate((runner, teammate), 1):
        peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|7|7|0|0|4|0|0|0|0|0|0|24|0|0|10.2|0|12")
        for item_id in range(1, 4):
            peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
        for i in range(6):
            kind = "PowerFuse" if i < 3 else "PowerBreaker"
            peer.send(f"C_NAV_ITEM|{player_id}|{240+i}|{kind}|4|0.5|4")
        for door_id, x, z in ((1, 12, 12), (2, 0, 24), (3, 24, 24)):
            peer.send(f"C_NAV_DOOR|{player_id}|{door_id}|{x}|0|{z}|{door_id}")
        peer.send(f"C_NAV_CHUNK|{player_id}|0|{open_grid_mask(7)}")
        peer.send(f"C_NAV_END|{player_id}")
    for peer in (runner, teammate):
        peer.wait("S_NAV_READY")
    runner.send("MOVE|1|13.8|0|12|0|0|0|0|1|0")
    runner.send("C_RUNNER_TAUNT|1")
    runner.wait("S_RUNNER_TAUNT|1")
    runner.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=1)
    runner.messages = [m for m in runner.messages if not m.startswith("S_MONSTER_STATE|3|")]
    runner.wait("S_MONSTER_STATE|3|Vision|Idle", timeout=1.5)
    # The failed route must not monopolize target selection.
    teammate.send("MOVE|2|10.1|0|13.5|0|0|0|0|1|0")
    runner.wait("S_PLAYER_DAMAGE|2|10|3", timeout=2)
    assert not any(m.startswith("S_DOOR_STATE|1|1") or m.startswith("S_PLAYER_DAMAGE|1|10|3")
                   for m in runner.messages), runner.messages[-10:]
    print("PASS locked route abandoned, alternative target acquired, locked door respected", flush=True)


def check(scenario):
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log,
                                  creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            pump(0.4)
            scenario()
        finally:
            for peer in peers:
                peer.close()
            peers.clear()
            server.terminate()
            server.wait(timeout=5)


if __name__ == "__main__":
    check(run)
    check(run_locked_route)
