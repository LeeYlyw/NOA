"""Shared settings for TCP regression tests using an isolated server."""
import os
from pathlib import Path

PORT = int(os.environ.get("NOA_TEST_PORT", "7777"))
TEST_SERVER = Path(os.environ.get("NOA_TEST_SERVER", Path(__file__).parent / "GameServer.exe"))
JOIN_CODE = "NOATEST2"
VERSION = 12
os.environ["NOA_SERVER_PORT"] = str(PORT)
os.environ["NOA_BIND_LOOPBACK"] = "1"
os.environ["NOA_JOIN_CODE"] = JOIN_CODE


def authenticate_if_requested(sock, packet):
    if packet.startswith("S_HELLO_REQUIRED|"):
        assert packet == f"S_HELLO_REQUIRED|{VERSION}", packet
        sock.sendall(f"C_HELLO|{VERSION}|{JOIN_CODE}\n".encode("ascii"))
