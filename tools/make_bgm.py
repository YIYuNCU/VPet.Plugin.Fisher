"""Synthesize the original looping lakeside BGM (Art/Audio/fishing_bgm.mp3).

All notes are synthesized from scratch (no samples, no third-party music).
The track is rendered into a circular buffer so pad, arpeggio and reverb tails
wrap seamlessly across the loop boundary, then encoded with ffmpeg/LAME.

Usage: python -X utf8 tools/make_bgm.py
"""
from pathlib import Path
import subprocess
import tempfile
import wave

import numpy as np

SR = 44100
BPM = 72.0
BEAT = 60.0 / BPM
BAR = 4 * BEAT
BARS = 16
LENGTH = int(round(BARS * BAR * SR))
N = LENGTH


def freq(midi: float) -> float:
    return 440.0 * 2 ** ((midi - 69) / 12)


def add(buffer: np.ndarray, start: int, mono: np.ndarray, pan: float = 0.0, gain: float = 1.0):
    """Add a mono event into the circular stereo buffer with equal-power pan."""
    if len(mono) == 0:
        return
    angle = (pan + 1.0) * np.pi / 4.0
    left = np.cos(angle) * gain
    right = np.sin(angle) * gain
    idx = (start + np.arange(len(mono))) % N
    np.add.at(buffer[:, 0], idx, mono * left)
    np.add.at(buffer[:, 1], idx, mono * right)


def envelope(n: int, attack: float, release: float) -> np.ndarray:
    env = np.ones(n)
    a = min(n, int(attack * SR))
    r = min(n, int(release * SR))
    if a > 0:
        env[:a] = 0.5 - 0.5 * np.cos(np.linspace(0, np.pi, a))
    if r > 0:
        env[-r:] *= 0.5 + 0.5 * np.cos(np.linspace(0, np.pi, r))
    return env


def pad_voice(f: float, dur: float, seed: int) -> np.ndarray:
    t = np.arange(int(dur * SR)) / SR
    rng = np.random.default_rng(seed)
    out = np.zeros_like(t)
    for detune, amp in ((-0.06, 0.45), (0.0, 0.6), (0.07, 0.4)):
        ff = f * 2 ** (detune / 12)
        phase = rng.uniform(0, 2 * np.pi)
        out += amp * (np.sin(2 * np.pi * ff * t + phase) + 0.18 * np.sin(2 * np.pi * 2 * ff * t + phase * 0.7))
    env = envelope(len(t), 1.2, 1.6)
    tremolo = 0.86 + 0.14 * np.sin(2 * np.pi * 0.17 * t + seed)
    return out * env * tremolo


def pluck(f: float, dur: float = 1.9, bright: float = 1.0) -> np.ndarray:
    t = np.arange(int(dur * SR)) / SR
    attack = np.clip(t / 0.006, 0, 1)
    decay = np.exp(-t * 2.9)
    body = np.sin(2 * np.pi * f * t)
    body += 0.30 * bright * np.sin(2 * np.pi * 2 * f * t) * np.exp(-t * 5.0)
    body += 0.12 * bright * np.sin(2 * np.pi * 3 * f * t) * np.exp(-t * 7.5)
    body += 0.05 * bright * np.sin(2 * np.pi * 4 * f * t) * np.exp(-t * 10.0)
    return body * attack * decay


def bass_voice(f: float, dur: float) -> np.ndarray:
    t = np.arange(int(dur * SR)) / SR
    env = envelope(len(t), 0.04, 0.35)
    tone = np.sin(2 * np.pi * f * t) + 0.22 * np.sin(2 * np.pi * 2 * f * t) + 0.06 * np.sin(2 * np.pi * 3 * f * t)
    return tone * env


# Root (bass) and pad tones per bar, plus arpeggio chord tones.
CHORDS = {
    "Dmaj7": (38, [50, 57, 61, 66], [62, 66, 69, 74, 78]),
    "Bm7":   (35, [47, 54, 57, 62], [59, 62, 66, 69, 74]),
    "Gmaj7": (43, [43, 50, 54, 59, 62], [55, 59, 62, 66, 71]),
    "A7sus4": (45, [45, 52, 55, 57, 62], [57, 62, 64, 67, 69]),
    "A7":    (45, [45, 52, 55, 57, 61], [57, 61, 64, 67, 69]),
    "F#m7":  (42, [42, 49, 54, 57, 61], [54, 57, 61, 64, 69]),
    "Em7":   (40, [40, 47, 52, 55, 59], [52, 55, 59, 62, 67]),
}
PROGRESSION = [
    "Dmaj7", "Bm7", "Gmaj7", "A7sus4",
    "F#m7", "Bm7", "Em7", "A7sus4",
    "Dmaj7", "Bm7", "Gmaj7", "A7",
    "Em7", "F#m7", "Gmaj7", "A7sus4",
]

# Sparse original melody: (bar, beat, midi, velocity)
MELODY = [
    (0, 0.0, 74, 0.9), (0, 2.0, 78, 0.75),
    (1, 1.0, 76, 0.8), (1, 3.0, 74, 0.7),
    (2, 0.0, 71, 0.85), (2, 2.0, 74, 0.75),
    (3, 1.0, 69, 0.8), (3, 3.0, 76, 0.65),
    (4, 0.0, 73, 0.85), (4, 2.0, 78, 0.75),
    (5, 1.0, 76, 0.75), (5, 3.0, 74, 0.7),
    (6, 0.0, 71, 0.8), (6, 1.5, 74, 0.7), (6, 3.0, 76, 0.75),
    (7, 1.0, 74, 0.75), (7, 3.0, 69, 0.65),
    (8, 0.0, 78, 0.85), (8, 1.5, 81, 0.7), (8, 3.0, 78, 0.65),
    (9, 0.0, 76, 0.8), (9, 2.0, 74, 0.7),
    (10, 0.0, 71, 0.8), (10, 2.0, 74, 0.75), (10, 3.5, 76, 0.6),
    (11, 0.5, 73, 0.7), (11, 2.0, 76, 0.75), (11, 3.5, 69, 0.6),
    (12, 0.0, 71, 0.8), (12, 1.5, 76, 0.7), (12, 3.0, 74, 0.65),
    (13, 0.0, 73, 0.8), (13, 2.0, 69, 0.65),
    (14, 0.0, 71, 0.8), (14, 1.5, 74, 0.7), (14, 3.0, 78, 0.75),
    (15, 0.0, 76, 0.75), (15, 1.5, 74, 0.65), (15, 3.0, 69, 0.6),
]

ARP_PATTERN = [0, 1, 2, 3, 4, 3, 2, 1]


def render() -> np.ndarray:
    dry = np.zeros((N, 2), dtype=np.float64)
    rng = np.random.default_rng(20261223)

    for bar, name in enumerate(PROGRESSION):
        root, pad_tones, arp_tones = CHORDS[name]
        bar_start = int(round(bar * BAR * SR))

        # Warm pad chord (overlaps slightly into next bar via release).
        for i, midi in enumerate(pad_tones):
            dur = BAR + 1.6
            voice = pad_voice(freq(midi), dur, seed=bar * 17 + i)
            pan = (-0.35, 0.25, -0.15, 0.35, 0.0)[i % 5]
            add(dry, bar_start, voice, pan, gain=0.052)

        # Soft bass: root on beat 1, fifth-ish root again on beat 3.
        bass = bass_voice(freq(root), 2 * BEAT + 0.25)
        add(dry, bar_start, bass, 0.0, gain=0.15)
        add(dry, bar_start + int(round(2 * BEAT * SR)), bass * 0.72, 0.0, gain=0.15)

        # Gentle plucked arpeggio on eighth notes, slightly humanized.
        for step in range(8):
            if bar % 4 == 3 and step == 7:
                continue
            t_beat = step * 0.5 + rng.uniform(-0.008, 0.008)
            start = bar_start + int(round(max(0.0, t_beat) * BEAT * SR))
            midi = arp_tones[ARP_PATTERN[step]]
            velocity = (0.72 if step in (0, 4) else 0.5) * rng.uniform(0.88, 1.08)
            pan = 0.38 * np.sin(step * 1.3 + bar * 0.7)
            add(dry, start, pluck(freq(midi)), pan, gain=0.11 * velocity)

    # Sparse bell-like melody with long tail.
    for bar, beat, midi, velocity in MELODY:
        start = int(round((bar * BAR + beat * BEAT) * SR))
        pan = 0.22 * np.sin(midi * 0.31)
        add(dry, start, pluck(freq(midi), dur=2.8, bright=0.75), pan, gain=0.16 * velocity)

    # Very soft lakeside air: band-limited noise with slow swell.
    noise = rng.standard_normal(N)
    spectrum = np.fft.rfft(noise)
    freqs = np.fft.rfftfreq(N, 1 / SR)
    shape = np.exp(-((freqs - 3200) / 1400) ** 2) + 0.35 * np.exp(-((freqs - 900) / 450) ** 2)
    shaped = np.fft.irfft(spectrum * shape, n=N)
    t = np.arange(N) / SR
    swell = 0.55 + 0.45 * np.sin(2 * np.pi * 0.055 * t + 0.4)
    air = shaped / (np.max(np.abs(shaped)) + 1e-9) * swell
    dry[:, 0] += air * 0.013
    dry[:, 1] += np.roll(air, 137) * 0.013

    # Circular stereo reverb: synthesize decaying filtered-noise impulse response.
    ir_len = int(2.6 * SR)
    ir_t = np.arange(ir_len) / SR
    ir = np.zeros((N, 2))
    for ch in range(2):
        grain = np.random.default_rng(77 + ch).standard_normal(ir_len)
        grain *= np.exp(-ir_t * 3.1)
        # darken the tail
        k = 48
        kernel = np.hanning(k) / np.hanning(k).sum()
        grain = np.convolve(grain, kernel, mode="same")
        ir[:ir_len, ch] = grain / np.sqrt(np.sum(grain ** 2))
    wet = np.zeros_like(dry)
    for ch in range(2):
        wet[:, ch] = np.fft.irfft(np.fft.rfft(dry[:, ch]) * np.fft.rfft(ir[:, ch]), n=N)
    mix = dry + 0.26 * wet

    # Soft high-pass (remove DC) and gentle normalization.
    mix -= mix.mean(axis=0, keepdims=True)
    peak = np.max(np.abs(mix))
    mix *= 0.80 / peak
    return mix


def write_wav(path: Path, stereo: np.ndarray):
    # Tiny raised-cosine fade at the boundary keeps the mp3 loop click-free.
    fade = int(0.012 * SR)
    stereo = stereo.copy()
    ramp = np.linspace(0.0, 1.0, fade)
    stereo[:fade] *= ramp[:, None]
    stereo[-fade:] *= ramp[::-1, None]
    pcm = np.clip(stereo * 32767.0, -32768, 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main():
    root = Path(__file__).resolve().parents[1]
    out = root / "VPet.Plugin.Fisher/Art/Audio/fishing_bgm.mp3"
    stereo = render()
    with tempfile.TemporaryDirectory() as tmp:
        wav = Path(tmp) / "fishing_bgm.wav"
        write_wav(wav, stereo)
        subprocess.run(
            ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-i", str(wav),
             "-codec:a", "libmp3lame", "-b:a", "192k", "-ar", str(SR), "-ac", "2",
             "-id3v2_version", "0", "-write_xing", "1", str(out)],
            check=True,
        )
    rms = float(np.sqrt(np.mean(stereo ** 2)))
    print(f"wrote {out} ({out.stat().st_size} bytes, {len(stereo) / SR:.2f}s, peak={np.max(np.abs(stereo)):.3f}, rms={rms:.3f})")


if __name__ == "__main__":
    main()
