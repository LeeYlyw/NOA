"""Test room-wide team pings and authoritative per-player cooldown."""
import subprocess
import tempfile
from network_test_support import TEST_SERVER
from test_reconnect import Peer, peers, pump, resume, restore
from test_power_restoration import upload_with_power


def run():
    first, second = Peer(), Peer()
    for role, peer in enumerate((first, second)):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{role}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(.2)
    first.send("C_START")
    tokens = []
    for peer in (first, second):
        tokens.append(peer.wait("S_SESSION").split("|")[1])
        seed = peer.wait("START").split("|")[1]
    for player, peer in enumerate((first, second), 1):
        upload_with_power(peer, player, seed)
    for peer in (first, second): peer.wait("S_NAV_READY")
    first.send("MOVE|1|1|0|1|0|0|0|0|1|0")
    second.send("MOVE|2|2|0|2|0|0|0|0|1|0")

    def accepted(peer, sender, kind, coords):
        peer.send(f"C_TEAM_PING|{kind}|{coords}")
        a = first.wait("S_TEAM_PING").split("|")
        b = second.wait("S_TEAM_PING").split("|")
        assert a == b and a[1:3] == [str(sender), str(kind)], (a,b)
        assert float(a[6]) == (10 if kind == 3 else 5)
        return [float(x) for x in a[3:6]]

    assert accepted(first, 1, 0, "100|0|100") == [1,0,1]
    for _ in range(25): first.send("C_TEAM_PING|0|1|0|1")
    pump(.2)
    assert not any(p.startswith("S_TEAM_PING|") for p in (first.messages + second.messages))
    assert accepted(second, 2, 3, "100|0|100") == [2,0,2]
    pump(2.05)
    assert accepted(first, 1, 2, "1|0|1") == [1,.5,1]
    assert accepted(second, 2, 1, "2|0|3") == [2,0,3]
    pump(2.05)
    assert accepted(first, 1, 4, "999|0|999") == [1,0,1]
    assert accepted(second, 2, 5, "999|0|999") == [2,0,2]
    pump(2.05)
    first.send("C_TEAM_PING|9|1|0|1")
    first.send("C_TEAM_PING|0|nan|0|1")
    pump(.2)
    assert not any(p.startswith("S_TEAM_PING|") for p in first.messages + second.messages)
    accepted(first, 1, 3, "1|0|1")
    first.close()
    second.wait("S_CONNECTION|1|0")
    first = resume(tokens[0])
    restore(first)
    snapshot = first.wait("S_TEAM_PING|1|3").split("|")
    assert 0 < float(snapshot[6]) <= 10
    print("PASS all six pings, per-sender 2-second cooldown, flood rejection, validated locations, malformed requests and reconnect snapshot", flush=True)


if __name__ == "__main__":
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log)
        try:
            pump(.4)
            run()
        finally:
            for peer in peers: peer.close()
            server.terminate()
            server.wait(timeout=5)
