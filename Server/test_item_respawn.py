"""Real 180-second TCP check on an isolated port; monsters use a separate island."""
import os
os.environ.setdefault("NOA_TEST_PORT", "7788")
import socket
import subprocess
import tempfile
import time
from network_test_support import PORT, TEST_SERVER
from test_reconnect import Peer, peers, pump, upload, resume, restore


def run():
    group = [Peer(), Peer()]
    for i, peer in enumerate(group):
        peer.wait("LOBBY")
        peer.send(f"C_ROLE|{i}")
        peer.send("C_READY|1")
        peer.heartbeat = True
    pump(.2)
    group[0].send("C_START")
    tokens = []
    mask = ["0"] * 10000
    for index in (0, 8890, 9090):
        mask[index], mask[index + 1] = "1", "2"
    mask = "".join(mask)
    for i, peer in enumerate(group, 1):
        tokens.append(peer.wait("S_SESSION").split("|")[1])
        seed = peer.wait("START").split("|")[1]
        original = peer.send
        def send(packet, original=original, i=i):
            if packet.startswith("C_NAV_BEGIN|"):
                packet = f"C_NAV_BEGIN|{i}|{seed}|100|100|0|0|2|4|4|1|180|0|180|180|0|176"
            if packet.startswith("C_NAV_CHUNK|"):
                for seq, offset in enumerate(range(0, len(mask), 512)):
                    original(f"C_NAV_CHUNK|{i}|{seq}|{mask[offset:offset+512]}")
                return
            if packet.startswith("C_NAV_END|"):
                original(f"C_NAV_ITEM|{i}|4000|Heal|1|0.85|1")
                original(f"C_NAV_ITEM|{i}|101|Resurrection|1|0.85|1")
                original(f"C_NAV_PROP|{i}|Bed|1|4000|1|0|1")
            original(packet)
        peer.send = send
        upload(peer, i, seed)
        peer.send = original
    for peer in group:
        peer.wait("S_NAV_READY")
    first = group[0]
    first.send("MOVE|1|1|0|1|0|0|0|0|1|0")
    first.send("C_PROP_USE|1|Bed|1")
    first.wait("S_PROP_STATE|Bed|1|1|1")
    for item, kind in [(4, "Stealth"), (4000, "Heal"), (1, "Clue")]:
        first.send(f"C_ITEM_PICKUP|1|{item}|{kind}")
        first.wait(f"S_ITEM_PICKUP|{item}")
    print("Waiting for the real 180-second respawn deadline...", flush=True)
    pump(175)
    assert not any(m.startswith("S_ITEM_RESPAWN|") for m in first.messages)
    records = [first.wait("S_ITEM_RESPAWN", 15), first.wait("S_ITEM_RESPAWN", 5)]
    for packet in records:
        assert group[1].wait("S_ITEM_RESPAWN") == packet
    assert {int(p.split("|")[1]) for p in records} == {4, 4000}
    pump(.3)
    assert not any(m.startswith("S_ITEM_RESPAWN|") for m in first.messages)
    hidden = next(p.split("|") for p in records if p.split("|")[1] == "4000")
    first.send(f"C_ITEM_PICKUP|1|{hidden[2]}|{hidden[3]}")
    first.wait(f"S_ITEM_PICKUP_DENIED|{hidden[2]}")
    first.send("C_PROP_USE|1|Bed|1")
    first.wait("S_PROP_STATE|Bed|1|1|1")
    first.send(f"C_ITEM_PICKUP|1|{hidden[2]}|{hidden[3]}")
    first.wait(f"S_ITEM_PICKUP|{hidden[2]}")
    first.close()
    first = resume(tokens[0])
    restore(first)
    assert all(packet in first.messages for packet in records)
    assert any(m.startswith("S_SNAPSHOT_ITEM|4|1|Stealth") for m in first.messages)
    first.send("MOVE|1|1|0|1|0|0|0|0|1|0")
    first.send("C_ITEM_USE|1|4|Stealth|1|1|0|1")
    first.wait("S_ITEM_USED|1|4")
    print("PASS 180s delay, two-client IDs/types, no clue/unpicked duplication, re-search gate, reconnect and old inventory use", flush=True)


if __name__ == "__main__":
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", PORT))
    with tempfile.TemporaryFile() as log:
        server = subprocess.Popen([str(TEST_SERVER)], stdout=log, stderr=log,
                                  creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            time.sleep(.5)
            run()
        finally:
            for peer in peers:
                peer.close()
            server.terminate()
            server.wait(timeout=5)
