"""Exercise the melee windup and close awareness through the production TCP server."""
import math
import subprocess
import tempfile

from network_test_support import TEST_SERVER
from test_reconnect import Peer, peers, pump
from test_runner_taunt import open_grid_mask


def start_open_match(spawns, roles=(0, 1)):
    first, second = Peer(), Peer()
    for role, peer in zip(roles, (first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{role}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    first.send("C_START")
    for peer in (first, second):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]

    size = 25
    mask = open_grid_mask(size)
    for player_id, peer in enumerate((first, second), 1):
        peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|{size}|{size}|0|0|1|0|0|0|{spawns}")
        for item_id in range(1, 4):
            peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
        peer.send(f"C_NAV_CHUNK|{player_id}|0|{mask}")
        peer.send(f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
        peer.send(f"C_NAV_END|{player_id}")
    for peer in (first, second):
        peer.wait("S_NAV_READY")
    return first, second


def run():
    first, second = start_open_match("2|0|2|2|0|22|15|0|12")
    # Monster 3 starts facing south. Approach from behind at 3.9 m,
    # outside the previous 2.5 m omnidirectional awareness range.
    first.send("MOVE|1|15|0|15.9|0|0|0|0|1|0")
    second.send("MOVE|2|24|0|24|0|0|0|0|1|0")
    chase = first.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=1).split("|")
    assert float(chase[8]) == 5.0, chase
    attack = first.wait("S_MONSTER_STATE|3|Vision|Attack", timeout=2).split("|")
    other = second.wait("S_MONSTER_STATE|3|Vision|Attack", timeout=2).split("|")
    assert attack == other, (attack, other)
    assert 0 < float(attack[15]) <= 0.30, attack
    assert math.dist((float(attack[4]), float(attack[6])), (15, 15.9)) > 2.0, attack

    # Walk away during the windup. A moving attack can still reach the player.
    first.send("MOVE|1|15|0|16.55|0|3|0|0|1|0")
    first.wait("S_PLAYER_DAMAGE|1|10|3", timeout=1)
    second.wait("S_PLAYER_DAMAGE|1|10|3", timeout=1)
    states = [packet.split("|") for packet in first.messages
              if packet.startswith("S_MONSTER_STATE|3|Vision|Attack|")]
    assert any(s[9] == "1" and float(s[8]) > 5.0 and math.dist((float(s[4]), float(s[6])),
                                         (float(attack[4]), float(attack[6]))) > 0.05
               for s in states), (attack, states)

    # Leave melee range after impact and resume chasing without the old 0.55 s movement lock.
    first.send("MOVE|1|15|0|17.9|0|3|0|0|1|0")
    first.messages = [m for m in first.messages if not m.startswith("S_MONSTER_STATE|3|")]
    first.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=0.45)
    print("PASS rear proximity detection, 5.0 m/s chase, lunge from beyond melee range, shared damage, recovery", flush=True)


def run_target_priority():
    first, runner = start_open_match("15|0|12|2|0|22|2|0|2", roles=(0, 3))
    first.send("MOVE|1|15|0|7.5|0|0|0|0|1|0")
    chase = first.wait("S_MONSTER_STATE|1|Vision|Chase", timeout=1).split("|")
    assert float(chase[8]) == 4.8, chase
    # A slightly closer runner must not steal the current target by proximity alone.
    runner.send("MOVE|2|16|0|9|0|0|0|0|1|0")
    attack = first.wait("S_MONSTER_STATE|1|Vision|Attack", timeout=2).split("|")
    assert math.dist((float(attack[4]), float(attack[6])), (15, 7.5)) <= 2.05, attack
    assert (float(attack[12]), float(attack[14])) == (15, 7.5), attack
    first.wait("S_PLAYER_DAMAGE|1|10|1", timeout=2)
    assert any(m.startswith("S_MONSTER_STATE|1|Vision|Attack|") and float(m.split("|")[8]) == 3.6
               for m in first.messages)
    assert not any(m.startswith("S_PLAYER_DAMAGE|2|10|1") for m in first.messages)
    runner.send("C_RUNNER_TAUNT|2")
    runner.wait("S_RUNNER_TAUNT|1")
    first.wait("S_PLAYER_DAMAGE|2|10|1", timeout=3)
    runner.close()
    first.wait("S_CONNECTION|2|0")
    first.wait("S_PLAYER_DAMAGE|1|10|1", timeout=3)
    print("PASS 4.8 m/s persistent chase, closer player does not steal target, taunt overrides, disconnect releases", flush=True)


def run_lunge_dodge():
    first, second = start_open_match("2|0|2|2|0|22|15|0|12")
    first.send("MOVE|1|15|0|15|0|0|0|0|1|0")
    second.send("MOVE|2|24|0|24|0|0|0|0|1|0")
    attack = first.wait("S_MONSTER_STATE|3|Vision|Attack", timeout=1).split("|")
    first.send("MOVE|1|15.9|0|15|0|6|1|0|1|0")
    pump(0.12)
    first.send("MOVE|1|16.8|0|15|0|6|1|0|1|0")
    pump(0.5)
    assert not any(m.startswith("S_PLAYER_DAMAGE|1|10|3") for m in first.messages)
    states = [m.split("|") for m in first.messages if m.startswith("S_MONSTER_STATE|3|Vision|Attack|")]
    assert any(s[9] == "1" and float(s[6]) > float(attack[6]) + 0.2 for s in states), states
    assert all(abs(float(s[4]) - float(attack[4])) < 0.05 for s in states), states
    print("PASS sideways dodge evades fixed-direction lunge", flush=True)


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
        peer.send(f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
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


def run_crowd_limit():
    first, second = start_open_match("15|0|16|19|0|12|13|0|16|17|0|16|19|0|13|15|0|15")
    first.send("MOVE|1|15|0|12|0|0|0|0|1|0")
    second.send("MOVE|2|15|0|11|0|0|0|0|1|0")
    pump(0.6)
    latest = {}
    for message in first.messages:
        if message.startswith("S_MONSTER_STATE|"):
            parts = message.split("|")
            latest[parts[1]] = parts[3]
    chasing = [mid for mid, state in latest.items() if state in ("Chase", "Attack")]
    assert len(latest) == 6 and len(chasing) == 4, (latest, chasing)
    print("PASS six monsters near two adjacent players limited to four simultaneous pursuers", flush=True)


def run_extended_detection():
    first, second = start_open_match("15|0|24|24|0|12|15|0|5")
    first.send("MOVE|1|15|0|12|0|0|0|0|1|0")
    second.send("MOVE|2|15|0|11|0|0|0|0|1|0")
    first.wait("S_MONSTER_STATE|1|Vision|Chase", timeout=1)
    first.wait("S_MONSTER_STATE|2|Sound|Chase", timeout=1)
    first.wait("S_MONSTER_STATE|3|Vision|Chase", timeout=1)
    print("PASS extended frontal and rear detection beyond former ranges", flush=True)


def run_joined_pursuits():
    first, second = start_open_match("5|0|17|12|0|10|5|0|18|19|0|17|24|0|10|19|0|18")
    first.send("MOVE|1|5|0|10|0|0|0|0|1|0")
    second.send("MOVE|2|19|0|10|0|0|0|0|1|0")
    for monster_id in (1, 3, 4, 6):
        first.wait(f"S_MONSTER_STATE|{monster_id}|Vision|Chase", timeout=1)
    first.wait("S_MONSTER_STATE|2|Sound|Attack", timeout=1)
    first.wait("S_MONSTER_STATE|5|Sound|Attack", timeout=1)
    pump(0.2)
    second.send("MOVE|2|16|0|10|0|0|0|0|1|0")
    first.messages.clear()
    pump(0.35)
    for monster_id in (1, 3, 4, 6):
        assert any(m.startswith(f"S_MONSTER_STATE|{monster_id}|Vision|Chase|") for m in first.messages), monster_id
    # The above four keep their target, while new pursuers are covered by run_crowd_limit.
    print("PASS existing melee pursuits continue as players move together", flush=True)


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
    check(run_target_priority)
    check(run_lunge_dodge)
    check(run_locked_route)
    check(run_crowd_limit)
    check(run_extended_detection)
    check(run_joined_pursuits)
