"""Synthesize the original per-scene background music loops.

All notes, percussion and ambient noise are synthesized from scratch (no samples,
no third-party music). Every track is rendered into a circular buffer so pad,
arpeggio and reverb tails wrap seamlessly across the loop boundary, then encoded
with ffmpeg/LAME.

Outputs (VPet.Plugin.Fisher/Art/Audio/):
  fishing_bgm_lake.mp3   - 萝莉湖畔 · 樱岸晨光 (D major, 72 BPM, 4/4, 24 bars)
  fishing_bgm_creek.mp3  - 枫叶溪谷 · 枫溪流韵 (E minor/G major, 88 BPM, 4/4, 24 bars)
  fishing_bgm_coast.mp3  - 晴空海岸 · 灯塔与潮 (C major, 72 BPM, 3/4, 24 bars)

Usage: python -X utf8 tools/make_bgm.py
"""
from pathlib import Path
import subprocess
import tempfile
import wave

import numpy as np

SR = 44100
TAU = 2 * np.pi


def midi_freq(midi: float) -> float:
    return 440.0 * 2 ** ((midi - 69) / 12)


def add(buf: np.ndarray, start: int, mono: np.ndarray, pan: float = 0.0, gain: float = 1.0):
    """Add a mono event into the circular stereo buffer with equal-power pan."""
    if len(mono) == 0 or gain == 0.0:
        return
    n = len(buf)
    start %= n
    angle = (pan + 1.0) * np.pi / 4.0
    left = np.cos(angle) * gain
    right = np.sin(angle) * gain
    pos = 0
    total = len(mono)
    while pos < total:
        take = min(total - pos, n - start)
        seg = mono[pos:pos + take]
        buf[start:start + take, 0] += seg * left
        buf[start:start + take, 1] += seg * right
        pos += take
        start = 0


def norm_peak(x: np.ndarray) -> np.ndarray:
    return x / (np.max(np.abs(x)) + 1e-9)


def fade_env(n: int, attack: float, release: float) -> np.ndarray:
    env = np.ones(n)
    a = min(n, int(attack * SR))
    r = min(n, int(release * SR))
    if a > 0:
        env[:a] = 0.5 - 0.5 * np.cos(np.linspace(0, np.pi, a))
    if r > 0:
        env[-r:] *= 0.5 + 0.5 * np.cos(np.linspace(0, np.pi, r))
    return env


def warm_pad(midi: float, dur: float, seed: int, bright: float = 1.0) -> np.ndarray:
    f = midi_freq(midi)
    n = int(dur * SR)
    t = np.arange(n) / SR
    rng = np.random.default_rng(seed)
    out = np.zeros(n)
    harmonics = [(1, 1.0), (2, 0.24 * bright), (3, 0.11 * bright), (4, 0.055 * bright), (5, 0.025 * bright)]
    for detune, amp in ((-0.09, 0.34), (-0.03, 0.28), (0.0, 0.46), (0.05, 0.30), (0.10, 0.32)):
        ff = f * 2 ** (detune / 12)
        phase = rng.uniform(0, TAU)
        for h, ha in harmonics:
            if ff * h < SR * 0.45:
                out += amp * ha * np.sin(TAU * ff * h * t + phase * h)
    env = fade_env(n, min(1.25, dur * 0.35), min(1.7, dur * 0.4))
    tremolo = 0.88 + 0.12 * np.sin(TAU * rng.uniform(0.12, 0.22) * t + seed)
    return norm_peak(out * env * tremolo)


def harp(midi: float, dur: float = 2.6) -> np.ndarray:
    f = midi_freq(midi)
    n = int(dur * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for h, amp, decay in ((1, 1.0, 2.2), (2, 0.48, 3.4), (3, 0.26, 5.0), (4, 0.16, 7.0),
                          (5, 0.10, 9.0), (6, 0.06, 11.0)):
        if f * h < SR * 0.45:
            out += amp * np.sin(TAU * f * h * t + 0.3 * h) * np.exp(-t * decay)
    attack = np.clip(t / 0.004, 0, 1)
    return norm_peak(out * attack)


def pluck(midi: float, dur: float = 1.9, bright: float = 1.0) -> np.ndarray:
    f = midi_freq(midi)
    n = int(dur * SR)
    t = np.arange(n) / SR
    attack = np.clip(t / 0.006, 0, 1)
    body = np.sin(TAU * f * t) * np.exp(-t * 2.9)
    body += 0.30 * bright * np.sin(TAU * 2 * f * t) * np.exp(-t * 5.0)
    body += 0.12 * bright * np.sin(TAU * 3 * f * t) * np.exp(-t * 7.5)
    body += 0.05 * bright * np.sin(TAU * 4 * f * t) * np.exp(-t * 10.0)
    return norm_peak(body * attack)


def marimba(midi: float, dur: float = 1.15, seed: int = 0) -> np.ndarray:
    f = midi_freq(midi)
    n = int(dur * SR)
    t = np.arange(n) / SR
    body = np.sin(TAU * f * t) * np.exp(-t * 5.2)
    body += 0.26 * np.sin(TAU * 4 * f * t + 0.2) * np.exp(-t * 14.0)
    body += 0.08 * np.sin(TAU * 9.2 * f * t) * np.exp(-t * 22.0)
    rng = np.random.default_rng(seed)
    click = rng.standard_normal(n) * np.exp(-t * 180.0) * 0.14
    attack = np.clip(t / 0.003, 0, 1)
    return norm_peak((body + click) * attack)


def bell(midi: float, dur: float = 3.2, _seed: int = 0) -> np.ndarray:
    f = midi_freq(midi)
    n = int(dur * SR)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for ratio, amp, decay in ((1.0, 1.0, 1.7), (2.01, 0.42, 2.7), (2.99, 0.25, 3.8),
                              (4.12, 0.14, 5.2), (5.43, 0.075, 7.0)):
        if f * ratio < SR * 0.46:
            out += amp * np.sin(TAU * f * ratio * t + ratio) * np.exp(-t * decay)
    attack = np.clip(t / 0.003, 0, 1)
    return norm_peak(out * attack)


def flute(midi: float, dur: float, seed: int = 0) -> np.ndarray:
    f = midi_freq(midi)
    n = max(1, int(dur * SR))
    t = np.arange(n) / SR
    rng = np.random.default_rng(seed)
    ramp = np.clip((t - 0.12) / 0.35, 0, 1)
    vibrato = 0.52 * np.sin(TAU * 5.1 * t + seed * 0.3) * ramp
    phi = TAU * f * t + vibrato
    tone = np.sin(phi) + 0.23 * np.sin(2 * phi) + 0.09 * np.sin(3 * phi) + 0.04 * np.sin(4 * phi)
    breath = rng.standard_normal(n)
    kernel = np.hanning(28)
    breath = np.convolve(breath, kernel / kernel.sum(), mode="same")
    breath *= 0.55 * np.sqrt(np.mean(tone ** 2) / (np.mean(breath ** 2) + 1e-9))
    env = fade_env(n, min(0.075, dur * 0.25), min(0.16, dur * 0.3))
    swell = 0.86 + 0.14 * np.sin(np.pi * np.clip(t / max(dur, 1e-6), 0, 1))
    return norm_peak((tone + breath) * env * swell)


def bass_voice(midi: float, dur: float) -> np.ndarray:
    f = midi_freq(midi)
    n = max(1, int(dur * SR))
    t = np.arange(n) / SR
    env = fade_env(n, 0.035, min(0.32, dur * 0.35))
    tone = np.sin(TAU * f * t) + 0.22 * np.sin(TAU * 2 * f * t) + 0.06 * np.sin(TAU * 3 * f * t)
    return norm_peak(tone * env)


def hand_drum(seed: int = 0, pitch: float = 92.0) -> np.ndarray:
    dur = 0.28
    n = int(dur * SR)
    t = np.arange(n) / SR
    f = pitch * (1.0 + 0.55 * np.exp(-t * 28.0))
    phase = TAU * np.cumsum(f) / SR
    body = np.sin(phase) * np.exp(-t * 15.0)
    rng = np.random.default_rng(seed)
    click = rng.standard_normal(n) * np.exp(-t * 130.0) * 0.10
    return norm_peak((body + click) * np.clip(t / 0.003, 0, 1))


def shaker(seed: int = 0) -> np.ndarray:
    dur = 0.11
    n = int(dur * SR)
    t = np.arange(n) / SR
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(n)
    noise = np.diff(noise, prepend=0.0)
    env = np.clip(t / 0.006, 0, 1) * np.exp(-t * 46.0)
    return norm_peak(noise * env)


def smooth_noise(n: int, seed: int, lowcut: float, highcut: float, slope: float = 2.0) -> np.ndarray:
    """Unit-RMS circular noise with a gentle band limit (no narrow hissy peaks)."""
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(n)
    spectrum = np.fft.rfft(noise)
    freqs = np.fft.rfftfreq(n, 1 / SR)
    hp = freqs ** 2 / (freqs ** 2 + lowcut ** 2)
    lp = 1.0 / (1.0 + (freqs / highcut) ** 2) ** (slope / 2.0)
    out = np.fft.irfft(spectrum * hp * lp, n=n)
    return out / (np.sqrt(np.mean(out ** 2)) + 1e-9)


def stereo_noise(n: int, seed: int, lowcut: float, highcut: float, slope: float = 2.0,
                 center: float = 0.8) -> tuple[np.ndarray, np.ndarray]:
    """Mostly-correlated stereo ambience with a small decorrelated side layer."""
    base = smooth_noise(n, seed, lowcut, highcut, slope)
    side = max(0.0, 1.0 - center * center) ** 0.5
    left = base * center + smooth_noise(n, seed + 101, lowcut * 1.2, highcut * 1.1, slope + 0.3) * side
    right = base * center + smooth_noise(n, seed + 202, lowcut * 1.2, highcut * 1.1, slope + 0.3) * side
    return left, right


def wave_envelope(n: int, dur: float, waves) -> np.ndarray:
    """Circular asymmetric swell envelope: (peak_fraction, amp, attack_s, release_s)."""
    t = np.arange(n) / SR
    env = np.zeros(n)
    for frac, amp, attack, release in waves:
        dt = (t - frac * dur + dur * 0.5) % dur - dur * 0.5
        up = (dt >= -attack) & (dt < 0)
        down = (dt >= 0) & (dt <= release)
        env[up] += amp * (0.5 - 0.5 * np.cos(np.pi * (dt[up] + attack) / attack))
        env[down] += amp * (0.5 + 0.5 * np.cos(np.pi * dt[down] / release))
    peak = float(np.max(env))
    return env / peak if peak > 0 else env


def apply_reverb(dry: np.ndarray, mix: float, seed: int, decay: float = 3.0) -> np.ndarray:
    n = len(dry)
    ir_len = int(2.7 * SR)
    ir_t = np.arange(ir_len) / SR
    wet = np.zeros_like(dry)
    for ch in range(2):
        grain = np.random.default_rng(seed + ch).standard_normal(ir_len)
        grain *= np.exp(-ir_t * decay)
        k = 48
        kernel = np.hanning(k) / np.hanning(k).sum()
        grain = np.convolve(grain, kernel, mode="same")
        ir = np.zeros(n)
        ir[:ir_len] = grain / np.sqrt(np.sum(grain ** 2))
        wet[:, ch] = np.fft.irfft(np.fft.rfft(dry[:, ch]) * np.fft.rfft(ir), n=n)
    out = dry + mix * wet
    out -= out.mean(axis=0, keepdims=True)
    return out


class Song:
    def __init__(self, bpm: float, beats_per_bar: float, bars: int):
        self.beat = 60.0 / bpm
        self.beats_per_bar = beats_per_bar
        self.bars = bars
        self.bar_seconds = self.beat * beats_per_bar
        self.n = int(round(bars * self.bar_seconds * SR))
        self.dry = np.zeros((self.n, 2), dtype=np.float64)

    def sec(self, bar: float, beat: float = 0.0) -> float:
        return (bar * self.beats_per_bar + beat) * self.beat

    def sample(self, bar: float, beat: float = 0.0) -> int:
        return int(round(self.sec(bar, beat) * SR))


def write_track(name: str, mix: np.ndarray, peak: float = 0.80) -> Path:
    root = Path(__file__).resolve().parents[1]
    out = root / "VPet.Plugin.Fisher/Art/Audio" / name
    mix = mix.copy()
    mix *= peak / (np.max(np.abs(mix)) + 1e-9)
    fade = int(0.004 * SR)
    ramp = np.linspace(0.0, 1.0, fade)
    mix[:fade] *= ramp[:, None]
    mix[-fade:] *= ramp[::-1, None]
    pcm = np.clip(mix * 32767.0, -32768, 32767).astype("<i2")
    with tempfile.TemporaryDirectory() as tmp:
        wav = Path(tmp) / (out.stem + ".wav")
        with wave.open(str(wav), "wb") as w:
            w.setnchannels(2)
            w.setsampwidth(2)
            w.setframerate(SR)
            w.writeframes(pcm.tobytes())
        subprocess.run(
            ["ffmpeg", "-y", "-hide_banner", "-loglevel", "error", "-i", str(wav),
             "-codec:a", "libmp3lame", "-b:a", "192k", "-ar", str(SR), "-ac", "2",
             "-id3v2_version", "0", "-write_xing", "1", str(out)],
            check=True,
        )
    rms = float(np.sqrt(np.mean(mix ** 2)))
    print(f"wrote {out.name}: {out.stat().st_size} bytes, {len(mix) / SR:.2f}s, peak={np.max(np.abs(mix)):.3f}, rms={rms:.3f}")
    return out


# ---------------------------------------------------------------------------
# 萝莉湖畔 · 樱岸晨光：D major, 72 BPM, 4/4, 24 bars (A 0-7 / B 8-15 / A' 16-23)
# ---------------------------------------------------------------------------
LAKE_CHORDS = {
    "Dmaj7": (38, [50, 57, 61, 66], [62, 66, 69, 74, 78]),
    "Bm7":   (35, [47, 54, 57, 62], [59, 62, 66, 69, 74]),
    "Gmaj7": (43, [43, 50, 54, 59, 62], [55, 59, 62, 66, 71]),
    "A7sus4": (45, [45, 52, 55, 57, 62], [57, 62, 64, 67, 69]),
    "F#m7":  (42, [42, 49, 54, 57, 61], [54, 57, 61, 64, 69]),
    "A":     (45, [45, 52, 57, 61, 64], [57, 61, 64, 69, 73]),
    "D/F#":  (42, [42, 50, 54, 57, 62], [54, 57, 62, 66, 69]),
    "Em7":   (40, [40, 47, 52, 55, 59], [52, 55, 59, 62, 67]),
    "A7":    (45, [45, 52, 55, 57, 61], [57, 61, 64, 67, 69]),
    "D":     (38, [38, 50, 54, 57, 62], [57, 62, 66, 69, 74]),
}
LAKE_PROGRESSION = [
    "Dmaj7", "Bm7", "Gmaj7", "A7sus4", "F#m7", "Bm7", "Em7", "A7sus4",
    "Dmaj7", "A", "Bm7", "F#m7", "Gmaj7", "D/F#", "Em7", "A7",
    "Dmaj7", "Bm7", "Gmaj7", "A7sus4", "F#m7", "Bm7", "Em7", "D",
]
LAKE_BELL_A = [
    (0, 0.0, 74), (0, 2.0, 78), (1, 1.0, 76), (1, 3.0, 74),
    (2, 0.0, 71), (2, 2.0, 74), (3, 1.0, 69), (3, 3.0, 76),
    (4, 0.0, 73), (4, 2.0, 78), (5, 1.0, 76), (5, 3.0, 74),
    (6, 0.0, 71), (6, 1.5, 74), (6, 3.0, 76), (7, 1.0, 74), (7, 3.0, 69),
]
LAKE_FLUTE_B = [
    (8, 0.0, 78, 1.9), (8, 2.1, 81, 1.1),
    (9, 0.0, 76, 1.1), (9, 1.4, 73, 0.8), (9, 2.4, 76, 1.3),
    (10, 0.0, 74, 1.9), (10, 2.3, 78, 1.1),
    (11, 0.0, 73, 1.7), (11, 2.0, 69, 1.5),
    (12, 0.0, 71, 1.0), (12, 1.1, 74, 1.0), (12, 2.2, 79, 1.5),
    (13, 0.0, 78, 1.8), (13, 2.3, 76, 1.1),
    (14, 0.0, 76, 1.0), (14, 1.2, 74, 0.9), (14, 2.3, 71, 1.3),
    (15, 0.0, 69, 1.8), (15, 2.0, 73, 0.7), (15, 2.8, 76, 0.8),
]
LAKE_BELL_A2 = [
    (16, 0.0, 78), (16, 2.0, 81), (17, 1.0, 78), (17, 2.6, 74),
    (18, 0.0, 74), (18, 2.0, 79), (19, 1.0, 76), (19, 3.0, 73),
]
LAKE_FLUTE_A2 = [
    (20, 0.0, 69, 1.3), (20, 1.5, 73, 1.2), (20, 2.9, 76, 0.8),
    (21, 0.0, 74, 1.8), (21, 2.1, 78, 1.2),
    (22, 0.0, 76, 1.2), (22, 1.4, 73, 0.8), (22, 2.4, 69, 1.4),
    (23, 0.0, 74, 2.6),
]


def render_lake() -> np.ndarray:
    song = Song(72.0, 4, len(LAKE_PROGRESSION))
    rng = np.random.default_rng(20261223)

    for bar, name in enumerate(LAKE_PROGRESSION):
        root, pad_tones, arp_tones = LAKE_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        for i, midi in enumerate(pad_tones):
            voice = warm_pad(midi, bar_len + 1.5, seed=bar * 17 + i, bright=1.0 + 0.25 * section)
            pan = (-0.36, 0.24, -0.14, 0.34, 0.0)[i % 5]
            add(song.dry, bar_start, voice, pan, gain=0.048 + 0.006 * section)
        if section == 1:
            for i, midi in enumerate(pad_tones[-2:]):
                voice = warm_pad(midi + 12, bar_len + 1.2, seed=bar * 19 + i + 50, bright=1.35)
                add(song.dry, bar_start, voice, 0.25 if i else -0.25, gain=0.019)
        elif section == 2:
            for i, midi in enumerate(pad_tones[1:4]):
                voice = warm_pad(midi + 12, bar_len + 1.3, seed=bar * 23 + i + 90, bright=1.4)
                add(song.dry, bar_start, voice, (0.3, -0.28, 0.1)[i], gain=0.023)

        bass = bass_voice(root, 2 * song.beat + 0.2)
        add(song.dry, bar_start, bass, 0.0, gain=0.15)
        add(song.dry, bar_start + int(round(2 * song.beat * SR)), bass * 0.72, 0.0, gain=0.15)
        if section > 0:
            fifth = bass_voice(root + 7, 0.55 * song.beat)
            add(song.dry, song.sample(bar, 3.5), fifth, 0.0, gain=0.075)

        pattern = [0, 1, 2, 3, 4, 3, 2, 1] if section == 0 else \
                  [0, 2, 1, 3, 4, 2, 3, 1] if section == 1 else \
                  [0, 1, 2, 4, 3, 2, 1, 3]
        for step in range(8):
            if section == 0 and step == 7 and bar % 2 == 1:
                continue
            t_beat = step * 0.5 + rng.uniform(-0.007, 0.007)
            start = song.sample(bar, max(0.0, t_beat))
            midi = arp_tones[pattern[step]]
            vel = (0.72 if step in (0, 4) else 0.5) * rng.uniform(0.9, 1.07) * (0.9 + 0.08 * section)
            pan = 0.38 * np.sin(step * 1.3 + bar * 0.7)
            add(song.dry, start, pluck(midi, 1.9, 0.85 + 0.1 * section), pan, gain=0.115 * vel)
        if section == 2:
            for step in (0, 4):
                midi = arp_tones[4] + 12
                add(song.dry, song.sample(bar, step), bell(midi, 2.4), 0.45 if step else -0.45,
                    gain=0.04 * rng.uniform(0.85, 1.1))

    for bar, beat, midi in LAKE_BELL_A:
        pan = 0.25 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 3.0), pan, gain=0.145)
    for bar, beat, midi, dur in LAKE_FLUTE_B:
        add(song.dry, song.sample(bar, beat), flute(midi, dur * song.beat * 0.97, seed=bar * 7 + midi),
            0.16 * np.sin(midi * 0.4), gain=0.155)
    for bar, beat, midi in LAKE_BELL_A2:
        pan = 0.25 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.8), pan, gain=0.125)
    for bar, beat, midi, dur in LAKE_FLUTE_A2:
        add(song.dry, song.sample(bar, beat), flute(midi, dur * song.beat * 0.97, seed=bar * 9 + midi),
            0.16 * np.sin(midi * 0.4), gain=0.165)

    # High spring wind chimes in the second and third sections.
    for bar, beat, midi in [(9, 2.9, 86), (12, 3.4, 90), (15, 1.7, 85),
                            (17, 0.2, 86), (19, 0.4, 90), (20, 2.0, 93), (22, 3.2, 86)]:
        add(song.dry, song.sample(bar, beat), bell(midi, 2.2), rng.uniform(-0.55, 0.55), gain=0.032)

    # Soft lakeside breeze: low-passed, mostly correlated, long slow swell (no hiss).
    breeze_l, breeze_r = stereo_noise(song.n, 31, 50, 360, slope=1.8, center=0.88)
    t = np.arange(song.n) / SR
    dur = song.n / SR
    swell = 0.68 + 0.17 * np.sin(TAU * 2 * t / dur + 0.5) + 0.09 * np.sin(TAU * 4 * t / dur + 1.2)
    song.dry[:, 0] += breeze_l * swell * 0.010
    song.dry[:, 1] += breeze_r * swell * 0.010
    return apply_reverb(song.dry, 0.27, seed=77, decay=3.0)


# ---------------------------------------------------------------------------
# 枫叶溪谷 · 枫溪流韵：E minor/G major, 88 BPM, 4/4, 24 bars
# ---------------------------------------------------------------------------
CREEK_CHORDS = {
    "Em7":   (40, [52, 55, 59, 62, 67], [59, 62, 64, 67, 71, 74]),
    "Cmaj7": (36, [48, 55, 59, 64, 67], [55, 59, 64, 67, 71, 76]),
    "Gadd9": (43, [50, 55, 57, 62, 67], [55, 59, 62, 67, 71, 74]),
    "Dsus4": (38, [50, 55, 57, 62, 67], [57, 62, 67, 69, 74, 79]),
    "D":     (38, [50, 54, 57, 62, 66], [57, 62, 66, 69, 74, 78]),
    "Am7":   (45, [45, 52, 55, 60, 64], [57, 60, 64, 67, 72, 76]),
    "Bm7":   (47, [47, 54, 57, 62, 66], [59, 62, 66, 69, 74, 78]),
    "B7sus4": (47, [47, 54, 57, 62, 64], [59, 64, 66, 69, 74, 76]),
    "G":     (43, [50, 55, 59, 62, 67], [55, 59, 62, 67, 71, 74]),
    "D/F#":  (42, [42, 50, 54, 57, 62], [54, 57, 62, 66, 69, 74]),
}
CREEK_PROGRESSION = [
    "Em7", "Cmaj7", "Gadd9", "Dsus4", "Em7", "Cmaj7", "Am7", "Bm7",
    "G", "D/F#", "Em7", "Cmaj7", "G", "Dsus4", "Cmaj7", "B7sus4",
    "Em7", "Cmaj7", "G", "D", "Am7", "Em7", "Cmaj7", "B7sus4",
]
CREEK_FLUTE_A = [
    (4, 0.0, 71, 1.4), (4, 1.5, 69, 0.9), (4, 2.5, 67, 1.1),
    (5, 0.0, 64, 1.8), (5, 2.2, 67, 1.2),
    (6, 0.0, 69, 1.3), (6, 1.4, 72, 0.9), (6, 2.4, 71, 1.2),
    (7, 0.0, 69, 1.1), (7, 1.3, 66, 1.0), (7, 2.5, 71, 1.0),
]
CREEK_FLUTE_B = [
    (8, 0.0, 74, 1.3), (8, 1.5, 71, 0.9), (8, 2.5, 67, 1.1),
    (9, 0.0, 69, 1.8), (9, 2.2, 66, 1.0),
    (10, 0.0, 67, 1.0), (10, 1.2, 71, 0.9), (10, 2.3, 76, 1.3),
    (11, 0.0, 74, 1.3), (11, 1.5, 72, 0.9), (11, 2.5, 71, 1.1),
    (12, 0.0, 74, 1.0), (12, 1.4, 76, 1.3), (12, 2.9, 74, 0.7),
    (13, 0.0, 69, 1.3), (13, 1.5, 67, 0.9), (13, 2.5, 66, 1.1),
    (14, 0.0, 64, 1.0), (14, 1.2, 67, 0.9), (14, 2.2, 71, 1.4),
    (15, 0.0, 69, 1.3), (15, 1.5, 66, 0.9), (15, 2.5, 71, 1.1),
]
CREEK_FLUTE_A2 = [
    (16, 0.0, 76, 1.2), (16, 1.4, 74, 0.7), (16, 2.4, 71, 1.1),
    (17, 0.0, 67, 1.0), (17, 1.2, 71, 0.9), (17, 2.3, 76, 1.2),
    (18, 0.0, 74, 1.3), (18, 1.5, 71, 0.9), (18, 2.5, 67, 1.1),
    (19, 0.0, 69, 1.1), (19, 1.4, 66, 0.9), (19, 2.4, 74, 1.2),
    (20, 0.0, 76, 0.9), (20, 1.1, 74, 0.9), (20, 2.1, 72, 0.9), (20, 3.1, 69, 0.7),
    (21, 0.0, 71, 1.8), (21, 2.2, 67, 1.1),
    (22, 0.0, 69, 1.0), (22, 1.2, 67, 0.8), (22, 2.1, 64, 1.4),
    (23, 0.0, 66, 1.1), (23, 1.4, 69, 0.9), (23, 2.4, 71, 1.1),
]


def render_creek() -> np.ndarray:
    song = Song(88.0, 4, len(CREEK_PROGRESSION))
    rng = np.random.default_rng(20261224)
    sixteenth = song.beat * 0.25

    for bar, name in enumerate(CREEK_PROGRESSION):
        root, pad_tones, arp_tones = CREEK_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        for i, midi in enumerate(pad_tones):
            voice = warm_pad(midi, bar_len + 0.9, seed=bar * 13 + i + 200, bright=1.15 + 0.2 * section)
            pan = (-0.32, 0.28, -0.12, 0.18, 0.34)[i % 5]
            add(song.dry, bar_start, voice, pan, gain=0.040 + 0.005 * section)
        if section == 2:
            for i, midi in enumerate(pad_tones[1:4]):
                voice = warm_pad(midi + 12, bar_len + 0.8, seed=bar * 29 + i + 240, bright=1.45)
                add(song.dry, bar_start, voice, (0.3, -0.26, 0.08)[i], gain=0.021)

        add(song.dry, bar_start, bass_voice(root, 1.35 * song.beat + 0.1), 0.0, gain=0.145)
        add(song.dry, song.sample(bar, 2.0), bass_voice(root, 0.9 * song.beat + 0.08), 0.0, gain=0.115)
        if section > 0:
            add(song.dry, song.sample(bar, 3.55), bass_voice(root + 7, 0.42 * song.beat), 0.0, gain=0.075)

        # Flowing marimba ostinato: sparse in A1, full sixteenths afterwards.
        pattern_a = [0, 2, 1, 3, 2, 4, 1, 2, 3, 2, 4, 3, 2, 1, 3, 2]
        pattern_b = [0, 2, 4, 2, 1, 3, 5, 3, 2, 4, 3, 1, 2, 5, 4, 2]
        pattern_c = [1, 2, 4, 2, 3, 4, 5, 4, 3, 2, 1, 2, 4, 3, 5, 4]
        pattern = pattern_a if bar < 8 else pattern_b if bar < 16 else pattern_c
        steps = [0, 2, 4, 6, 8, 10, 12, 14] if bar < 4 else range(16)
        for step in steps:
            t_beats = step * 0.25 + rng.uniform(-0.006, 0.006)
            midi = arp_tones[pattern[step]]
            acc = 1.0 if step in (0, 4, 8, 12) else 0.62 if step % 2 == 0 else 0.48
            vel = acc * rng.uniform(0.88, 1.08) * (0.85 + 0.08 * section)
            pan = 0.42 * np.sin(step * 0.9 + bar * 0.8)
            add(song.dry, song.sample(bar, max(0.0, t_beats)), marimba(midi, 1.05, seed=bar * 100 + step),
                pan, gain=0.105 * vel)

        # Plucked chord arpeggio in eighths, entering from bar 4.
        if bar >= 4:
            for step in range(8):
                if step in (7,) and bar % 4 == 3:
                    continue
                midi = arp_tones[(step * 2 + bar) % len(arp_tones)]
                t_beats = step * 0.5 + rng.uniform(-0.006, 0.006)
                pan = -0.35 * np.sin(step * 1.1 + bar * 0.5)
                add(song.dry, song.sample(bar, max(0.0, t_beats)), pluck(midi, 1.5, 0.9),
                    pan, gain=0.070 * (0.72 if step % 2 == 0 else 0.55) * (0.85 + 0.08 * section))

        # Soft hand percussion from bar 4 onwards.
        if bar >= 4:
            for step in (2, 6, 10, 14):
                add(song.dry, song.sample(bar, step * 0.25), shaker(seed=bar * 16 + step),
                    0.4 if step in (6, 14) else -0.4, gain=0.032 + 0.008 * section)
            if section > 0:
                for beat, gain in ((0.0, 0.070), (2.5, 0.045)):
                    add(song.dry, song.sample(bar, beat), hand_drum(seed=bar * 3 + int(beat * 10), pitch=88.0),
                        0.0, gain=gain)

    for bar, beat, midi, dur in CREEK_FLUTE_A + CREEK_FLUTE_B + CREEK_FLUTE_A2:
        section_gain = 0.135 if bar < 8 else 0.155 if bar < 16 else 0.165
        add(song.dry, song.sample(bar, beat), flute(midi, dur * song.beat * 0.97, seed=bar * 11 + midi),
            0.18 * np.sin(midi * 0.37), gain=section_gain)

    # Light octave answer bells in the return section.
    for bar, beat, midi in [(17, 3.1, 83), (19, 3.2, 86), (20, 3.7, 88), (22, 2.9, 88), (23, 3.4, 83)]:
        add(song.dry, song.sample(bar, beat), bell(midi, 2.0), rng.uniform(-0.5, 0.5), gain=0.028)

    # Flowing stream: layered low/mid murmur with slow organic drift (no high hiss).
    n, dur = song.n, song.n / SR
    t = np.arange(n) / SR
    low_l, low_r = stereo_noise(n, 41, 80, 560, slope=1.7, center=0.85)
    mid_l, mid_r = stereo_noise(n, 43, 260, 950, slope=2.3, center=0.84)
    high_l, high_r = stereo_noise(n, 47, 650, 1550, slope=3.0, center=0.88)
    e1 = 0.68 + 0.18 * np.sin(TAU * 2 * t / dur + 0.4) + 0.10 * np.sin(TAU * 3 * t / dur + 1.7)
    e2 = 0.62 + 0.20 * np.sin(TAU * 3 * t / dur - 0.8) + 0.10 * np.sin(TAU * 5 * t / dur + 0.3)
    song.dry[:, 0] += low_l * e1 * 0.0095 + mid_l * e2 * 0.0042 + high_l * e2 * 0.0009
    song.dry[:, 1] += low_r * e1 * 0.0095 + mid_r * e2 * 0.0042 + high_r * e2 * 0.0009
    return apply_reverb(song.dry, 0.21, seed=91, decay=3.3)


# ---------------------------------------------------------------------------
# 晴空海岸 · 灯塔与潮：C major, 72 BPM, 3/4, 24 bars
# ---------------------------------------------------------------------------
COAST_CHORDS = {
    "Cmaj7":  (36, [48, 55, 59, 64, 67], [55, 60, 64, 67, 72, 76]),
    "Am7":    (45, [45, 52, 55, 60, 64], [57, 60, 64, 67, 72, 76]),
    "Fmaj7":  (41, [41, 48, 53, 57, 60], [53, 57, 60, 64, 69, 72]),
    "Gsus4":  (43, [43, 50, 55, 60, 62], [55, 60, 62, 67, 72, 74]),
    "G":      (43, [43, 50, 55, 59, 62], [55, 59, 62, 67, 71, 74]),
    "Em7":    (40, [40, 47, 52, 55, 59], [52, 55, 59, 62, 64, 67]),
    "C/E":    (40, [48, 55, 60, 64, 67], [55, 60, 64, 67, 72, 76]),
    "Dm7":    (38, [50, 53, 57, 60, 65], [53, 57, 60, 62, 65, 69]),
    "G7sus4": (43, [43, 50, 55, 60, 65], [55, 60, 62, 67, 70, 74]),
}
COAST_PROGRESSION = [
    "Cmaj7", "Am7", "Fmaj7", "Gsus4", "Cmaj7", "Em7", "Fmaj7", "G7sus4",
    "Am7", "Em7", "Fmaj7", "C/E", "Dm7", "Am7", "Fmaj7", "Gsus4",
    "Cmaj7", "Am7", "Fmaj7", "G", "Em7", "Fmaj7", "Gsus4", "Cmaj7",
]
COAST_BELL_A = [
    (0, 0.0, 76), (0, 2.0, 79), (1, 1.0, 76), (1, 2.5, 72),
    (2, 0.0, 69), (2, 2.0, 72), (3, 1.0, 74), (3, 2.5, 67),
    (4, 0.0, 76), (4, 2.0, 79), (5, 0.0, 71), (5, 2.0, 76),
    (6, 1.0, 72), (6, 2.5, 69), (7, 0.5, 74), (7, 2.0, 67),
]
COAST_FLUTE_B = [
    (8, 0.0, 76, 1.4), (8, 1.5, 74, 0.7), (8, 2.2, 72, 0.8),
    (9, 0.0, 71, 1.6), (9, 1.8, 67, 1.1),
    (10, 0.0, 69, 1.2), (10, 1.2, 72, 1.0), (10, 2.3, 76, 0.9),
    (11, 0.0, 74, 1.5), (11, 1.5, 72, 1.3),
    (12, 0.0, 65, 1.2), (12, 1.2, 69, 1.0), (12, 2.3, 74, 1.0),
    (13, 0.0, 76, 1.4), (13, 1.5, 72, 0.8), (13, 2.3, 69, 0.9),
    (14, 0.0, 69, 1.0), (14, 1.0, 72, 0.8), (14, 1.9, 76, 1.4),
    (15, 0.0, 74, 1.8), (15, 2.0, 67, 1.0),
]
COAST_FLUTE_A2 = [
    (16, 0.0, 76, 1.2), (16, 1.3, 79, 1.0), (16, 2.4, 76, 0.9),
    (17, 0.0, 72, 1.0), (17, 1.1, 76, 1.0), (17, 2.2, 69, 1.0),
    (18, 0.0, 69, 1.0), (18, 1.0, 72, 1.0), (18, 2.0, 76, 1.2),
    (19, 0.0, 74, 1.2), (19, 1.3, 71, 0.8), (19, 2.2, 79, 1.0),
    (20, 0.0, 71, 1.2), (20, 1.2, 76, 1.0), (20, 2.2, 79, 1.0),
    (21, 0.0, 69, 1.0), (21, 1.0, 72, 1.0), (21, 2.0, 76, 1.2),
    (22, 0.0, 74, 1.5), (22, 1.5, 72, 1.0),
    (23, 0.0, 76, 2.5),
]


def render_coast() -> np.ndarray:
    song = Song(72.0, 3, len(COAST_PROGRESSION))
    rng = np.random.default_rng(20261225)

    for bar, name in enumerate(COAST_PROGRESSION):
        root, pad_tones, arp_tones = COAST_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        for i, midi in enumerate(pad_tones):
            voice = warm_pad(midi, bar_len + 1.5, seed=bar * 13 + i + 400, bright=1.05 + 0.22 * section)
            pan = (-0.38, 0.26, -0.16, 0.32, 0.0)[i % 5]
            add(song.dry, bar_start, voice, pan, gain=0.052 + 0.006 * section)
        if section >= 1:
            for i, midi in enumerate(pad_tones[-2:]):
                voice = warm_pad(midi + 12, bar_len + 1.25, seed=bar * 19 + i + 450, bright=1.35)
                add(song.dry, bar_start, voice, (-0.3, 0.3)[i], gain=0.020 + 0.004 * section)

        add(song.dry, bar_start, bass_voice(root, 1.75 * song.beat + 0.15), 0.0, gain=0.15)
        add(song.dry, song.sample(bar, 1.75), bass_voice(root, 1.1 * song.beat + 0.1), 0.0, gain=0.10)
        if section > 0:
            add(song.dry, song.sample(bar, 2.35), bass_voice(root + 7, 0.55 * song.beat), 0.0, gain=0.065)

        # Rolling 3/4 harp arpeggio, six eighths per bar.
        pattern = [0, 2, 1, 3, 4, 3] if section == 0 else \
                  [0, 2, 3, 1, 4, 2] if section == 1 else \
                  [0, 1, 2, 4, 3, 5]
        for step in range(6):
            if bar < 2 and step == 5:
                continue
            t_beats = step * 0.5 + rng.uniform(-0.007, 0.007)
            midi = arp_tones[pattern[step]]
            acc = 0.95 if step == 0 else 0.62 if step in (2, 4) else 0.52
            vel = acc * rng.uniform(0.9, 1.06) * (0.88 + 0.07 * section)
            pan = 0.36 * np.sin(step * 1.1 + bar * 0.6)
            add(song.dry, song.sample(bar, max(0.0, t_beats)), harp(midi, 2.8),
                pan, gain=0.105 * vel)
        if section == 2:
            add(song.dry, song.sample(bar, 2.5), bell(arp_tones[5] + 12, 2.6), 0.42 if bar % 2 else -0.42,
                gain=0.030)

    for bar, beat, midi in COAST_BELL_A:
        pan = 0.24 * np.sin(midi * 0.3)
        add(song.dry, song.sample(bar, beat), bell(midi, 3.6), pan, gain=0.13)
    for bar, beat, midi, dur in COAST_FLUTE_B:
        add(song.dry, song.sample(bar, beat), flute(midi, dur * song.beat * 0.97, seed=bar * 11 + midi),
            0.17 * np.sin(midi * 0.36), gain=0.15)
    for bar, beat, midi, dur in COAST_FLUTE_A2:
        add(song.dry, song.sample(bar, beat), flute(midi, dur * song.beat * 0.97, seed=bar * 17 + midi),
            0.17 * np.sin(midi * 0.36), gain=0.16)

    # Lighthouse sparkle answers in the return section.
    for bar, beat, midi in [(17, 2.6, 84), (18, 2.7, 88), (19, 2.6, 86), (20, 2.7, 88),
                            (21, 2.6, 84), (22, 2.6, 86), (23, 1.5, 88), (23, 2.2, 84)]:
        add(song.dry, song.sample(bar, beat), bell(midi, 2.4), rng.uniform(-0.55, 0.55), gain=0.028)

    # Ocean waves: deep, smooth, mostly-correlated swells with a quiet lagging foam layer.
    n, dur = song.n, song.n / SR
    wave_env = wave_envelope(n, dur, [
        (0.10, 1.00, 4.6, 8.6),
        (0.36, 0.82, 3.8, 8.2),
        (0.61, 0.94, 4.8, 9.0),
        (0.86, 0.76, 3.6, 7.6),
    ])
    foam_env = 0.72 * np.roll(wave_env, int(1.2 * SR)) + 0.28 * np.roll(wave_env, int(2.1 * SR))
    wave_l, wave_r = stereo_noise(n, 51, 40, 430, slope=1.8, center=0.84)
    foam_l, foam_r = stereo_noise(n, 55, 350, 1200, slope=2.8, center=0.88)
    song.dry[:, 0] += wave_l * wave_env * 0.034 + foam_l * foam_env * 0.0030
    song.dry[:, 1] += wave_r * wave_env * 0.034 + foam_r * foam_env * 0.0030
    return apply_reverb(song.dry, 0.30, seed=113, decay=2.8)


def main():
    write_track("fishing_bgm_lake.mp3", render_lake())
    write_track("fishing_bgm_creek.mp3", render_creek())
    write_track("fishing_bgm_coast.mp3", render_coast())


if __name__ == "__main__":
    main()
