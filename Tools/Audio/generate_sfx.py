"""Generates the game's sound effects as WAV files.

    python Tools/Audio/generate_sfx.py

Writes 44.1 kHz mono 16-bit files to Assets/_Project/Resources/Audio/. GameAudio loads them by
file name, so a recording dropped in with the same name replaces a generated sound.

Standard library only. Every sound is built from seeded noise, sine sweeps, filters and envelopes,
so a rerun writes the same bytes. Edit the recipe and rerun; don't hand-edit the WAVs.
"""

import math
import os
import random
import struct
import wave

RATE = 44100
OUT_DIR = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "_Project", "Resources", "Audio")
TAU = 2.0 * math.pi


# ---------------------------------------------------------------- building blocks

def silence(seconds):
    return [0.0] * int(RATE * seconds)


def noise(seconds, seed):
    rng = random.Random(seed)
    return [rng.uniform(-1.0, 1.0) for _ in range(int(RATE * seconds))]


def decay(samples, rate, attack=0.0005):
    """Exponential decay (rate per second) with a short linear attack so nothing starts on a click."""
    attack_n = max(1, int(RATE * attack))
    out = []
    for i, s in enumerate(samples):
        env = math.exp(-rate * i / RATE)
        if i < attack_n:
            env *= i / attack_n
        out.append(s * env)
    return out


def hump(samples, power=1.0):
    """Rise-and-fall envelope across the whole buffer."""
    n = max(1, len(samples) - 1)
    return [s * math.sin(math.pi * i / n) ** power for i, s in enumerate(samples)]


def sweep(seconds, f_start, f_end, curve=1.0):
    """Sine whose pitch glides from f_start to f_end."""
    n = int(RATE * seconds)
    out = []
    phase = 0.0
    for i in range(n):
        t = (i / max(1, n - 1)) ** curve
        phase += TAU * (f_start + (f_end - f_start) * t) / RATE
        out.append(math.sin(phase))
    return out


def tone(seconds, freq, harmonics=((1, 1.0),)):
    n = int(RATE * seconds)
    return [sum(a * math.sin(TAU * freq * h * i / RATE) for h, a in harmonics) for i in range(n)]


def lowpass(samples, cutoff):
    a = 1.0 - math.exp(-TAU * cutoff / RATE)
    out = []
    y = 0.0
    for s in samples:
        y += a * (s - y)
        out.append(y)
    return out


def highpass(samples, cutoff):
    low = lowpass(samples, cutoff)
    return [s - l for s, l in zip(samples, low)]


def bandpass(samples, f_start, f_end=None, q=2.0):
    """State-variable band-pass; the centre can glide from f_start to f_end."""
    if f_end is None:
        f_end = f_start
    n = len(samples)
    low = band = 0.0
    damp = 1.0 / q
    out = []
    for i, s in enumerate(samples):
        centre = f_start + (f_end - f_start) * (i / max(1, n - 1))
        f = 2.0 * math.sin(math.pi * min(centre, RATE / 6.5) / RATE)
        low += f * band
        high = s - low - damp * band
        band += f * high
        out.append(band)
    return out


def gain(samples, amount):
    return [s * amount for s in samples]


def mix(*layers):
    """Sums layers. A layer is a buffer, or (buffer, start_seconds)."""
    placed = []
    for layer in layers:
        if isinstance(layer, tuple):
            buf, start = layer
            placed.append((buf, int(RATE * start)))
        else:
            placed.append((layer, 0))
    length = max(len(buf) + start for buf, start in placed)
    out = [0.0] * length
    for buf, start in placed:
        for i, s in enumerate(buf):
            out[start + i] += s
    return out


def drive(samples, amount):
    """Soft clipping: thickens transients the way a loud source saturates a microphone."""
    return [math.tanh(s * amount) for s in samples]


def room(samples, seconds=0.25, level=0.25, seed=7):
    """A few decaying echoes: enough of a tail that a shot doesn't sound like it was fired in a void."""
    rng = random.Random(seed)
    out = list(samples) + silence(seconds)
    for _ in range(9):
        delay = int(RATE * rng.uniform(0.011, seconds * 0.8))
        amount = level * rng.uniform(0.35, 1.0) * math.exp(-6.0 * delay / RATE)
        for i, s in enumerate(samples):
            out[i + delay] += s * amount
    return lowpass(out, 9000)


def fade_out(samples, seconds=0.01):
    n = min(len(samples), int(RATE * seconds))
    out = list(samples)
    for i in range(n):
        out[-1 - i] *= i / n
    return out


def normalize(samples, peak):
    top = max(abs(s) for s in samples) or 1.0
    return [s * peak / top for s in samples]


def write(name, samples, peak=0.9):
    samples = normalize(fade_out(samples), peak)
    os.makedirs(OUT_DIR, exist_ok=True)
    path = os.path.join(OUT_DIR, name + ".wav")
    with wave.open(path, "wb") as f:
        f.setnchannels(1)
        f.setsampwidth(2)
        f.setframerate(RATE)
        f.writeframes(b"".join(struct.pack("<h", int(max(-1.0, min(1.0, s)) * 32767)) for s in samples))
    print(f"{name}.wav  {len(samples) / RATE:.2f}s")


# ---------------------------------------------------------------- recipes

def gunshot(seed, body_from, body_to, body_decay, crack_decay, crack_cut, tail_decay, tail_cut, length, push):
    crack = decay(highpass(noise(length, seed), crack_cut), crack_decay)
    body = decay(sweep(length, body_from, body_to, 0.5), body_decay)
    tail = decay(lowpass(noise(length, seed + 1), tail_cut), tail_decay)
    dry = drive(mix(gain(crack, 1.0), gain(body, 0.9), gain(tail, 0.55)), push)
    return room(dry, seconds=0.22, level=0.3, seed=seed)


def click(seed, centre, ring, seconds=0.05, sharp=140.0):
    snap = decay(bandpass(noise(seconds, seed), centre, q=3.0), sharp)
    metal = decay(tone(seconds, ring, ((1, 1.0), (1.51, 0.5), (2.76, 0.25))), sharp * 0.6)
    return mix(snap, gain(metal, 0.35))


def whoosh(seed, seconds, f_from, f_mid, f_to, q):
    half = seconds / 2.0
    rising = bandpass(noise(half, seed), f_from, f_mid, q)
    falling = bandpass(noise(half, seed + 1), f_mid, f_to, q)
    return hump(rising + falling, 1.4)


def footstep(seed, cutoff, weight):
    thud = decay(lowpass(noise(0.13, seed), cutoff), 42.0, attack=0.002)
    heel = decay(sweep(0.13, 150.0 * weight, 70.0, 0.6), 55.0)
    scuff = decay(bandpass(noise(0.13, seed + 5), 2600.0, q=1.2), 70.0)
    return mix(thud, gain(heel, 0.5), (gain(scuff, 0.10), 0.012))


def pluck(freq, seconds, rate=7.0):
    return decay(tone(seconds, freq, ((1, 1.0), (2, 0.35), (3, 0.12))), rate, attack=0.004)


def melody(notes, step, hold):
    return mix(*[(pluck(freq, hold), i * step) for i, freq in enumerate(notes)])


def main():
    # Firearms. The rifle is a sharp crack, the shotgun a heavy boom, the pistol a short pop.
    write("rifle_fire", gunshot(11, 190, 70, 30, 55, 1800, 14, 3200, 0.30, 2.6))
    write("shotgun_fire", gunshot(21, 130, 42, 16, 30, 900, 9, 2200, 0.45, 3.4))
    write("pistol_fire", gunshot(31, 300, 120, 45, 80, 2400, 22, 4200, 0.20, 2.2), peak=0.8)

    # Reload: magazine out, magazine in, bolt.
    slide = hump(bandpass(noise(0.12, 41), 1800, 3400, 1.5), 1.0)
    write("reload", mix(
        click(42, 2400, 1700),
        (gain(slide, 0.25), 0.16),
        (click(43, 1900, 1300, 0.06), 0.36),
        (click(44, 3200, 2300, 0.05), 0.58),
        (click(45, 2600, 1900, 0.05), 0.64),
    ), peak=0.7)
    write("dry_fire", click(51, 3400, 2600, 0.05, 180.0), peak=0.55)

    # Blades.
    write("slash", whoosh(61, 0.20, 700, 3200, 1100, 2.2), peak=0.75)
    write("knife_throw", whoosh(71, 0.16, 1800, 5200, 2600, 3.0), peak=0.6)

    # Impacts: a body is a dull thud, a wall is a hard tick with a little ring.
    write("impact_flesh", mix(
        decay(lowpass(noise(0.14, 81), 700), 38.0),
        gain(decay(sweep(0.14, 140, 60, 0.6), 34.0), 0.8),
    ), peak=0.8)
    write("impact_wall", mix(
        decay(highpass(noise(0.12, 91), 2200), 90.0),
        gain(decay(tone(0.12, 3100, ((1, 1.0), (1.47, 0.5))), 60.0), 0.3),
        gain(decay(lowpass(noise(0.12, 92), 500), 50.0), 0.5),
    ), peak=0.7)

    # Footsteps: four takes so a walk doesn't sound like a metronome.
    for i, (cutoff, weight) in enumerate([(620, 1.0), (540, 0.92), (700, 1.06), (580, 0.97)], start=1):
        write(f"footstep_{i}", footstep(100 + i * 3, cutoff, weight), peak=0.7)

    # Traps.
    write("trap_alarm", mix(*[
        (decay(tone(0.09, 1320 if i % 2 == 0 else 990, ((1, 1.0), (3, 0.3), (5, 0.12))), 14.0, attack=0.003), i * 0.11)
        for i in range(4)
    ]), peak=0.6)
    write("snare_snap", mix(
        click(121, 1500, 1400, 0.08, 70.0),
        (click(122, 2300, 2100, 0.10, 40.0), 0.03),
        gain(decay(sweep(0.2, 220, 80, 0.5), 30.0), 0.6),
    ), peak=0.8)

    # Match events.
    write("prep_tick", decay(tone(0.10, 880, ((1, 1.0), (2, 0.25))), 38.0, attack=0.002), peak=0.5)
    boom = decay(sweep(0.9, 110, 32, 0.4), 5.5)
    blast = decay(lowpass(noise(0.9, 131), 1400), 9.0)
    debris = gain(decay(highpass(noise(0.9, 132), 1500), 5.0), 0.18)
    write("breach", room(drive(mix(boom, gain(blast, 0.9), debris), 2.8), seconds=0.35, level=0.35, seed=133))

    c5, e5, g5, c6 = 523.25, 659.25, 783.99, 1046.5
    a4, f4, d4, a3 = 440.0, 349.23, 293.66, 220.0
    write("match_win", melody([c5, e5, g5, c6], 0.13, 0.75), peak=0.6)
    write("match_lose", melody([a4, f4, d4, a3], 0.20, 0.85), peak=0.6)


if __name__ == "__main__":
    main()
