"""TCP regression: an unreachable decoy must not suppress normal monster AI."""
import subprocess
import tempfile

from network_test_support import TEST_SERVER
from test_reconnect import Peer, peers, pump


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

    # Two nearby but disconnected walkable regions.
    edges = [0] * 25
    for z in range(5):
        for x in range(5):
            i = z * 5 + x
            if x < 4 and x != 1:
                edges[i] |= 1
                edges[i + 1] |= 2
            if z < 4:
                edges[i] |= 4
                edges[i + 5] |= 8
    mask = "".join(format(edge, "X") for edge in edges)
    for player_id, peer in enumerate((first, second), 1):
        peer.send(f"C_NAV_BEGIN|{player_id}|{seed}|5|5|0|0|2|4|4|1|0|0|4|8|0|4")
        for item_id in range(1, 4):
            peer.send(f"C_NAV_ITEM|{player_id}|{item_id}|Clue|1|0.85|1")
        peer.send(f"C_NAV_ITEM|{player_id}|100|Decoy|0|0|1")
        peer.send(f"C_NAV_CHUNK|{player_id}|0|{mask}")
        peer.send(f"C_NAV_PROP|{player_id}|ExitDoor|1|0|1|0|1")
        peer.send(f"C_NAV_END|{player_id}")
    for peer in (first, second):
        peer.wait("S_NAV_READY")

    first.send("MOVE|1|0|0|1|0|0|0|0|1|0")
    first.send("C_ITEM_PICKUP|1|100|Decoy")
    first.wait("S_ITEM_PICKUP|100")
    first.send("C_ITEM_USE|1|100|Decoy|0|0|0|2")
    first.wait("S_ITEM_USED|1|100")
    second.wait("S_ITEM_USED|1|100")
    first.messages.clear()
    pump(2)
    states = [packet.split("|") for packet in first.messages
              if packet.startswith("S_MONSTER_STATE|")]
    assert any(state[1] == "1" and state[3] == "Investigate" for state in states), states[-8:]
    blocked = [state for state in states if state[1] == "2"]
    assert blocked and all(state[3] != "Investigate" for state in blocked), blocked
    print("PASS reachable monster follows the decoy; disconnected monster continues normal AI", flush=True)


if __name__ == "__main__":
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log)
        try:
            pump(0.4)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
