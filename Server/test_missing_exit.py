"""Reject a match even when both clients omit the exit door identically."""
from test_melee_chase import check
from test_reconnect import Peer, pump, upload


def run():
    first, second = Peer(), Peer()
    for role, peer in enumerate((first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{role}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(0.2)
    first.send("C_START")
    for player_id, peer in enumerate((first, second), 1):
        peer.wait("S_SESSION")
        seed = peer.wait("START").split("|")[1]
        original = peer.send
        def send(packet):
            if not packet.startswith(f"C_NAV_PROP|{player_id}|ExitDoor|"):
                original(packet)
        peer.send = send
        upload(peer, player_id, seed)
        peer.send = original
    for peer in (first, second):
        peer.wait("S_NAV_ERROR|Exit door missing")
    print("PASS both missing exit doors rejected before game start", flush=True)


if __name__ == "__main__":
    check(run)
