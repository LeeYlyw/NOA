"""Replay real Unity navigation uploads against the production C++ TCP server."""
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
import json
import math
import os
import select
import socket
import subprocess
import time
from network_test_support import VERSION

ROOT = Path(__file__).resolve().parents[1]
FIXTURES = ROOT / "Library" / "ServerMap100" / "fixtures"
SERVER = ROOT / "Server" / "GameServer.exe"


class Match:
    def __init__(self, port):
        self.port = port
        self.sockets = []
        self.buffers = {}
        self.packets = []
        self.authenticated = []
        self.next_ping = 0

    def connect(self):
        sock = socket.create_connection(("127.0.0.1", self.port), timeout=10)
        self.sockets.append(sock)
        self.buffers[sock] = b""
        return sock

    def send(self, sock, packet):
        sock.sendall((packet + "\n").encode("utf-8"))

    def pump(self, seconds):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            if time.monotonic() >= self.next_ping:
                for sock in self.authenticated:
                    self.send(sock, "C_PING")
                self.next_ping = time.monotonic() + 2
            for sock in select.select(self.sockets, [], [], 0.02)[0]:
                data = sock.recv(65536)
                if not data:
                    raise RuntimeError("Server disconnected")
                self.buffers[sock] += data
                while b"\n" in self.buffers[sock]:
                    line, self.buffers[sock] = self.buffers[sock].split(b"\n", 1)
                    packet = line.decode("utf-8").strip()
                    self.packets.append((sock, packet))
                    if packet.startswith("S_NAV_ERROR|"):
                        raise RuntimeError(packet)

    def wait(self, sock, prefix, timeout=10):
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            for i, (sender, packet) in enumerate(self.packets):
                if sender == sock and packet.split("|")[0] == prefix:
                    return self.packets.pop(i)[1]
            self.pump(0.03)
        raise RuntimeError("Missing " + prefix)

    def states(self, sock):
        result = {}
        for sender, packet in self.packets:
            if sock != sender or not packet.startswith("S_MONSTER_STATE|"):
                continue
            fields = packet.split("|")
            result.setdefault(int(fields[1]), []).append(
                (fields[3], float(fields[4]), float(fields[6]), float(fields[7])))
        return result


class Map:
    def __init__(self, lines):
        header = next(line.split("|") for line in lines if line.startswith("C_NAV_BEGIN|"))
        self.width, self.height = map(int, header[3:5])
        self.ox, self.oz, self.step = map(float, header[5:8])
        self.edges = [int(ch, 16) for line in lines if line.startswith("C_NAV_CHUNK|")
                      for ch in line.split("|")[3]]
        self.doors = [(float(f[3]), float(f[5])) for line in lines
                      if line.startswith("C_NAV_DOOR|") for f in [line.split("|")]]

    def center(self, cell):
        return self.ox + cell % self.width * self.step, self.oz + cell // self.width * self.step

    def closest(self, x, z):
        bx, bz = round((x-self.ox)/self.step), round((z-self.oz)/self.step)
        cells = [iz*self.width+ix for iz in range(bz-2, bz+3) for ix in range(bx-2, bx+3)
                 if 0 <= ix < self.width and 0 <= iz < self.height and self.edges[iz*self.width+ix]]
        return min(cells, key=lambda cell: math.dist((x, z), self.center(cell)), default=None)

    def step_ok(self, a, b):
        dx, dz = b % self.width - a % self.width, b // self.width - a // self.width
        bit = {(1,0):1, (-1,0):2, (0,1):4, (0,-1):8}.get((dx,dz),0)
        return bool(self.edges[a] & bit)

    def line_clear(self, start, end, check_doors=True):
        distance = math.dist(start, end)
        samples = max(1, math.ceil(distance / (self.step*.25)))
        previous = self.closest(*start)
        for i in range(1, samples+1):
            t = i/samples
            point = tuple(a+(b-a)*t for a,b in zip(start,end))
            if check_doors and any(math.dist(point, door) < 1.6 for door in self.doors):
                return False
            cell = self.closest(*point)
            if cell is None or previous is None:
                return False
            if cell != previous:
                if not self.step_ok(previous, cell):
                    x, z = cell % self.width, previous // self.width
                    via_x = z*self.width+x
                    via_z = (cell//self.width)*self.width+previous%self.width
                    if not (self.step_ok(previous,via_x) and self.step_ok(via_x,cell)
                            and self.step_ok(previous,via_z) and self.step_ok(via_z,cell)):
                        return False
            previous = cell
        return True

    def target(self, state, sound=False):
        _, x, z, yaw = state
        forward = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
        center = self.closest(x,z)
        if center is None: return None
        cx, cz = center % self.width, center // self.width
        candidates = []
        for iz in range(max(0,cz-7),min(self.height,cz+8)):
            for ix in range(max(0,cx-7),min(self.width,cx+8)):
                cell = iz*self.width+ix
                if not self.edges[cell]: continue
                px,pz = self.center(cell)
                distance = math.dist((x,z),(px,pz))
                if not 3.1 <= distance <= (7.85 if sound else 5.5): continue
                dot = ((px-x)*forward[0]+(pz-z)*forward[1])/distance
                if dot < (0.82 if sound else 0.1): continue
                if self.line_clear((x,z),(px,pz)):
                    candidates.append((dot + (2 if sound and distance > 7.1 else 0),px,pz))
        return max(candidates, default=None)


def test(index, fixture, patrol_seconds=6, pursuit_seconds=4):
    port = 18200 + index
    env = dict(os.environ, NOA_SERVER_PORT=str(port), NOA_BIND_LOOPBACK="1", NOA_JOIN_CODE="NOATEST2")
    lines = fixture.read_text(encoding="utf-8-sig").splitlines()
    maze = Map(lines)
    match = Match(port)
    with (ROOT / "Library" / "ServerMap100" / "server_logs" / f"{fixture.stem}.{port}.log").open("w") as log:
        server = subprocess.Popen([str(SERVER)], env=env, stdout=log, stderr=log,
                                  creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            time.sleep(.25)
            first, second = match.connect(), match.connect()
            for role,sock in enumerate((first,second)):
                match.wait(sock,"S_HELLO_REQUIRED")
                match.send(sock,f"C_HELLO|{VERSION}|NOATEST2")
                match.wait(sock,"ID")
                match.authenticated.append(sock)
                match.send(sock,f"C_ROLE|{role}")
                match.send(sock,"C_READY|1")
            match.pump(.25)
            match.send(first,"C_START")
            for sock in (first,second):
                match.wait(sock,"START")
            for player,sock in enumerate((first,second),1):
                packets = ["|".join([f[0], str(player), *f[2:]]) for line in lines for f in [line.split("|")]]
                sock.sendall(("\n".join(packets)+"\n").encode())
            for sock in (first,second): match.wait(sock,"S_NAV_READY",20)
            match.pump(patrol_seconds)
            states = match.states(first)
            if len(states)!=6: raise RuntimeError(f"Expected six monsters, got {len(states)}")
            moved = [mid for mid,series in states.items() if
                     max(math.dist((s[1],s[2]),(series[0][1],series[0][2])) for s in series)>.5]
            off_grid = sum(1 for series in states.values() for s in series
                           if maze.closest(s[1],s[2]) is None)
            selected = []
            for sound in (False,True):
                choices = [(mid,maze.target(series[-1],sound)) for mid,series in states.items()
                           if (mid in (2,5)) == sound]
                candidates = [(mid,target) for mid,target in choices if target is not None]
                selected.append(candidates[index % len(candidates)] if candidates else None)
            match.packets.clear()
            for player, (sock, selection) in enumerate(zip((first,second),selected),1):
                if selection:
                    _,(_,x,z) = selection
                    match.send(sock, f"MOVE|{player}|{x:.2f}|0|{z:.2f}|0|0|0|0|1|0")
            match.pump(pursuit_seconds)
            pursuit = match.states(first)
            checks = []
            chase_approach = None
            sound_events = []
            for sound,selection in enumerate(selected):
                if selection is None:
                    checks.append("no_target")
                    continue
                mid,_ = selection
                events = [s[0] for s in pursuit.get(mid,[])]
                if sound:
                    sound_events = sorted(set(events))
                checks.append("pass" if ("Attack" in events or "Chase" in events if sound else "Chase" in events) else "not_observed")
                if not sound and pursuit.get(mid):
                    target = selection[1][1:]
                    start_distance = math.dist(states[mid][-1][1:3], target)
                    chase_approach = round(start_distance - min(math.dist(s[1:3],target) for s in pursuit[mid]),2)
            blocked_steps = sum(1 for tracks in (states,pursuit) for series in tracks.values()
                                for a,b in zip(series,series[1:])
                                if math.dist(a[1:3],b[1:3]) > .05 and
                                not maze.line_clear(a[1:3],b[1:3],check_doors=False))
            return dict(seed=int(fixture.stem), moved=moved, off_grid=off_grid, vision=checks[0], sound=checks[1],
                        vision_monster=selected[0][0] if selected[0] else None,
                        sound_monster=selected[1][0] if selected[1] else None,
                        chase_approach=chase_approach, sound_events=sound_events,
                        blocked_steps=blocked_steps)
        finally:
            for sock in match.sockets: sock.close()
            if server.poll() is None:
                server.terminate()
                server.wait(timeout=5)


def main():
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--patrol-seconds", type=float, default=6)
    parser.add_argument("--pursuit-seconds", type=float, default=4)
    parser.add_argument("--output", default="results.json")
    args = parser.parse_args()
    paths = sorted(FIXTURES.glob("*.txt"),key=lambda p:int(p.stem))
    assert len(paths)==100, len(paths)
    (ROOT/"Library"/"ServerMap100"/"server_logs").mkdir(exist_ok=True)
    results = []
    with ThreadPoolExecutor(max_workers=8) as pool:
        jobs = {pool.submit(test,i,p,args.patrol_seconds,args.pursuit_seconds):p for i,p in enumerate(paths)}
        for future in as_completed(jobs):
            try: result = future.result()
            except Exception as error: result = dict(seed=int(jobs[future].stem),error=str(error))
            results.append(result)
            print(json.dumps(result),flush=True)
    (ROOT/"Library"/"ServerMap100"/args.output).write_text(json.dumps(results,indent=2))
    print("COMPLETE",len(results),flush=True)

if __name__ == "__main__":
    main()
