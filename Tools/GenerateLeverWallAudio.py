"""Generate deterministic wall-lift engage and return sounds."""

from pathlib import Path
import math
import random
import struct
import wave


RATE = 48000
OUTPUT = Path(__file__).resolve().parents[1] / "Assets/Resources/Audio/Props"


def generate(raising):
    duration = 0.9 if raising else 1.1
    rng = random.Random(11101 if raising else 11102)
    low_noise = 0.0
    phase = 0.0
    samples = []
    for index in range(round(RATE * duration)):
        t = index / RATE
        progress = t / duration
        noise = rng.random() * 2 - 1
        low_noise = low_noise * 0.94 + noise * 0.06
        if raising:
            # Heavy initial thud, then a short descending wall rumble.
            thud = (0.7 * math.sin(2 * math.pi * 64 * t) + 0.35 * low_noise) * math.exp(-13 * t)
            frequency = 94 - 46 * progress
            phase += 2 * math.pi * frequency / RATE
            motor = (0.22 * math.sin(phase) + 0.12 * math.sin(2 * phase) +
                     0.16 * low_noise) * math.sin(math.pi * progress) ** 0.7
            value = thud + motor
        else:
            # Higher, rising motor whine as the wall returns to its stop.
            frequency = 68 + 115 * progress
            phase += 2 * math.pi * frequency / RATE
            envelope = min(1.0, t / 0.08) * min(1.0, (duration - t) / 0.23)
            motor = (0.34 * math.sin(phase) + 0.16 * math.sin(2 * phase) +
                     0.1 * low_noise) * envelope
            stop_age = t - 0.87
            stop = 0.0 if stop_age < 0 else (0.16 * math.sin(2 * math.pi * 78 * stop_age) +
                                             0.09 * noise) * math.exp(-23 * stop_age)
            value = motor + stop
        samples.append(value * min(1.0, t / 0.004) * min(1.0, (duration - t) / 0.012))
    return samples


def write(name, samples):
    peak = max(abs(value) for value in samples)
    frames = b"".join(struct.pack("<h", round(max(-1, min(1, value / peak * 0.86)) * 32767))
                      for value in samples)
    with wave.open(str(OUTPUT / name), "wb") as output:
        output.setnchannels(1)
        output.setsampwidth(2)
        output.setframerate(RATE)
        output.writeframes(frames)


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)
    write("LeverWallRaise.wav", generate(True))
    write("LeverWallLower.wav", generate(False))
