"""Synthesize the original per-scene background music loops from jianpu scores.

Workflow: jianpu score tables -> MIDI files (docs/1.0.1/midi) -> audio synthesis.
All notes, percussion and ambient noise are synthesized from scratch (no samples,
no third-party music). Every track is rendered into a circular buffer so pad,
arpeggio and reverb tails wrap seamlessly across the loop boundary, then encoded
with ffmpeg/LAME.

Outputs (VPet.Plugin.Fisher/Art/Audio/):
  fishing_bgm_lake.mp3 / _boss.mp3   - 萝莉湖畔 · 樱岸晨光 (D major, 72 BPM, 4/4, 32 bars)
  fishing_bgm_creek.mp3 / _boss.mp3  - 枫叶溪谷 · 枫溪流韵 (G major/E minor, 88 BPM, 4/4, 24 bars)
  fishing_bgm_coast.mp3 / _boss.mp3  - 晴空海岸 · 灯塔与潮 (C major, 72 BPM, 3/4, 32 bars)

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
    harmonics = [(1, 1.0), (2, 0.20 * bright), (3, 0.08 * bright), (4, 0.035 * bright), (5, 0.015 * bright)]
    for detune, amp in ((-0.035, 0.28), (-0.015, 0.30), (0.0, 0.48), (0.015, 0.30), (0.035, 0.28)):
        ff = f * 2 ** (detune / 12)
        phase = rng.uniform(0, TAU)
        for h, ha in harmonics:
            if ff * h < SR * 0.45:
                out += amp * ha * np.sin(TAU * ff * h * t + phase * h)
    env = fade_env(n, min(1.0, dur * 0.30), min(1.2, dur * 0.32))
    tremolo = 0.94 + 0.06 * np.sin(TAU * rng.uniform(0.10, 0.18) * t + seed)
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


def guzheng(midi: float, dur: float = 3.0, seed: int = 0, bend: float = 0.0,
            slide_from: float = 0.0, vibrato: float = 0.016) -> np.ndarray:
    """Synthesized guzheng pluck: warm string harmonics, long natural ring and subtle vibrato."""
    f = midi_freq(midi)
    n = max(1, int(dur * SR))
    t = np.arange(n) / SR
    rng = np.random.default_rng(seed)
    offset = np.zeros(n)
    if slide_from != 0.0:
        ramp = np.clip(t / 0.14, 0, 1)
        smooth = ramp * ramp * (3 - 2 * ramp)
        offset += slide_from * (1.0 - smooth)
    if bend != 0.0:
        ramp = np.clip((t - 0.14) / 0.24, 0, 1)
        smooth = ramp * ramp * (3 - 2 * ramp)
        offset += bend * smooth
    if vibrato:
        start = 0.62
        depth = vibrato * np.clip((t - start) / 0.85, 0, 1)
        offset += depth * np.sin(TAU * 4.0 * t + seed * 0.37)
    freq = f * 2.0 ** (offset / 12.0)
    phase = TAU * np.cumsum(freq) / SR
    out = np.zeros(n)
    max_h = min(14, max(4, int(SR * 0.42 / f)))
    for k in range(1, max_h + 1):
        inharm = k * np.sqrt(1.0 + 0.00010 * k * k)
        amp = (0.72 + 0.28 * abs(np.cos(k * 0.55 + seed * 0.13))) / (k ** 1.28)
        # Singing low-order sustain with faster upper-harmonic damping (warm, never harsh).
        env = np.exp(-t * (0.48 + 0.34 * (k ** 1.18)))
        p1 = rng.uniform(0, TAU)
        p2 = rng.uniform(0, TAU)
        out += amp * env * (0.86 * np.sin(phase * inharm + p1) +
                            0.14 * np.sin(phase * inharm * 1.0005 + p2))
    out *= np.clip(t / 0.003, 0, 1)
    rel = min(n, int(0.32 * SR))
    if rel > 0:
        out[-rel:] *= 0.5 + 0.5 * np.cos(np.linspace(0, np.pi, rel))
    return norm_peak(out)


def add_guzheng_phrase(song, notes, gain: float, pan: float = 0.0, seed: int = 0):
    """Add sparse, ringing guzheng phrases with optional rolled dyads/chords (叠音).

    Item format: (bar, beat, midi_or_tuple, dur_beats[, bend[, vel[, roll_s]]]).
    """
    rng = np.random.default_rng(seed + 991)
    for i, item in enumerate(notes):
        bar, beat, pitch, dur_beats = item[:4]
        bend = item[4] if len(item) > 4 else 0.0
        vel = item[5] if len(item) > 5 else 1.0
        roll_s = item[6] if len(item) > 6 else 0.045
        pitches = pitch if isinstance(pitch, (tuple, list)) else (pitch,)
        # True ringing sustain so long notes bloom across barlines and overlap gently.
        seconds = min(11.0, max(1.8, dur_beats * song.beat * 1.15 + 1.2))
        base_start = song.sample(bar, beat) + int(round(rng.uniform(-0.016, 0.016) * SR))
        count = len(pitches)
        for j, midi in enumerate(pitches):
            is_top = j == count - 1
            # Only long, steady melody notes carry very subtle vibrato; dyad supports/bends stay pure.
            vib = 0.016 if is_top and dur_beats >= 3.0 and bend == 0.0 else 0.0
            note_bend = bend if is_top else 0.0
            note_vel = vel * (1.0 if is_top else (0.68 + 0.08 * (j / max(1, count - 1))))
            offset_s = j * roll_s + (0.0 if j == 0 else rng.uniform(-0.006, 0.006))
            note_pan = float(np.clip(
                pan + (0.0 if count == 1 else -0.11 + 0.22 * (j / (count - 1))) + 0.05 * np.sin(i * 1.7 + seed),
                -0.48, 0.48,
            ))
            voice = guzheng(midi, seconds, seed=seed + i * 17 + j * 5, bend=note_bend, vibrato=vib)
            add(song.dry, base_start + int(round(offset_s * SR)), voice, note_pan, gain * note_vel)


def add_guzheng_gliss(song, end_abs_beat: float, midis, span_beats: float, gain: float,
                      pan_from: float = -0.38, pan_to: float = 0.38, seed: int = 0):
    count = len(midis)
    if count == 0:
        return
    step = span_beats / count
    for i, midi in enumerate(midis):
        beat_pos = end_abs_beat - span_beats + i * step
        pan = pan_from + (pan_to - pan_from) * (i / max(1, count - 1))
        swell = 0.68 + 0.32 * np.sin(np.pi * (i + 0.5) / count)
        voice = guzheng(midi, 2.6, seed=seed + i * 7, vibrato=0.0)
        add(song.dry, int(round(beat_pos * song.beat * SR)), voice, pan, gain * swell)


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


def filtered_noise(n: int, shape_fn, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    noise = rng.standard_normal(n)
    spectrum = np.fft.rfft(noise)
    freqs = np.fft.rfftfreq(n, 1 / SR)
    out = np.fft.irfft(spectrum * shape_fn(freqs), n=n)
    return out / (np.max(np.abs(out)) + 1e-9)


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
    # Circular arrangement + circular reverb: no boundary fade, so the last sample flows into the first.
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
# 萝莉湖畔 · 樱岸晨光：D major, 72 BPM, 4/4, 32 bars (A 0-7 / B 8-15 / C 变奏 16-23 / A' 24-31)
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
    "Bm7", "Gmaj7", "Em7", "A7sus4", "Bm7", "Gmaj7", "Em7", "A7",
    "Dmaj7", "Bm7", "Gmaj7", "A7sus4", "F#m7", "Bm7", "Em7", "A7",
]
LAKE_BELL_A = [
    (0, 0.0, 74), (0, 2.0, 78), (1, 1.0, 76), (1, 3.0, 74),
    (2, 0.0, 71), (2, 2.0, 74), (3, 1.0, 69), (3, 3.0, 76),
    (4, 0.0, 73), (4, 2.0, 78), (5, 1.0, 76), (5, 3.0, 74),
    (6, 0.0, 71), (6, 1.5, 74), (6, 3.0, 76), (7, 1.0, 74), (7, 3.0, 69),
]
LAKE_BELL_A2 = [
    (24, 0.0, 78), (24, 2.0, 81), (25, 1.0, 78), (25, 2.6, 74),
    (26, 0.0, 74), (26, 2.0, 79), (27, 1.0, 76), (27, 3.0, 73),
]
# Closing phrase: A7 pickup (C#5) resolves into the opening D5 motif across the loop.
LAKE_BELL_LOOP = [
    (28, 0.5, 73), (28, 2.0, 69),
    (29, 0.5, 71), (29, 2.0, 74),
    (30, 0.5, 76), (30, 2.0, 71),
    (31, 0.5, 69), (31, 1.5, 76), (31, 2.5, 73),
]
# Middle variation C (bars 16-23): syncopated bell theme over Bm7-Gmaj7-Em7-A7.
LAKE_BELL_C = [
    (16, 0.0, 78), (16, 1.2, 81), (16, 2.5, 78),
    (17, 0.5, 79), (17, 1.6, 78), (17, 2.8, 74),
    (18, 0.0, 76), (18, 1.2, 71), (18, 2.4, 74),
    (19, 0.5, 74), (19, 1.6, 76), (19, 2.8, 79),
    (20, 0.0, 78), (20, 1.2, 83), (20, 2.5, 78),
    (21, 0.5, 79), (21, 1.6, 81), (21, 2.9, 79),
    (22, 0.0, 76), (22, 1.2, 74), (22, 2.5, 71),
    (23, 0.5, 73), (23, 1.6, 76), (23, 3.0, 73),
]
# Warm bell lead for B; the closing A' bells resolve back into the opening motif.
LAKE_BELL_B = [
    (8, 0.0, 78), (8, 1.4, 81), (8, 2.8, 78),
    (9, 0.5, 76), (9, 2.0, 73),
    (10, 0.0, 78), (10, 1.5, 74),
    (11, 0.6, 73), (11, 2.2, 69),
    (12, 0.0, 74), (12, 1.5, 79), (12, 2.9, 78),
    (13, 0.7, 74), (13, 2.2, 69),
    (14, 0.0, 76), (14, 1.5, 71), (14, 2.8, 74),
    (15, 0.8, 73), (15, 2.2, 69), (15, 3.1, 76),
]
# Variation C plucked syncopated quarter-note broken chords (beat, arp index).
LAKE_PLUCK_C = [(0.0, 0), (0.75, 2), (1.75, 1), (2.75, 4)]



# ---------------------------------------------------------------------------
# 枫叶溪谷 · 枫溪流韵：G major/E minor, 88 BPM, 4/4, 24 bars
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


# ---------------------------------------------------------------------------
# 晴空海岸 · 灯塔与潮：C major, 72 BPM, 3/4, 32 bars
#   A 0-7 / B 8-15 / C 变奏 16-23 / A' 24-31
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
    "Am7", "Fmaj7", "C/E", "G", "Dm7", "Em7", "Fmaj7", "Gsus4",
    "Cmaj7", "Am7", "Fmaj7", "G", "Em7", "Fmaj7", "Gsus4", "G",
]
COAST_BELL_A = [
    (0, 0.0, 76), (0, 2.0, 79), (1, 1.0, 76), (1, 2.5, 72),
    (2, 0.0, 69), (2, 2.0, 72), (3, 1.0, 74), (3, 2.5, 67),
    (4, 0.0, 76), (4, 2.0, 79), (5, 0.0, 71), (5, 2.0, 76),
    (6, 1.0, 72), (6, 2.5, 69), (7, 0.5, 74), (7, 2.0, 67),
]
COAST_BELL_A2 = [
    (24, 1.5, 84), (25, 2.0, 88), (26, 1.5, 86), (27, 2.0, 88),
    (28, 1.0, 84), (28, 2.3, 81),
    (29, 0.8, 84), (29, 2.2, 81),
    (30, 0.9, 79), (30, 2.0, 81),
    (31, 0.5, 83), (31, 1.4, 79), (31, 2.3, 74),
]
# Variation C (bars 16-23, 3/4): flowing bell answer phrase over Am7-Fmaj7-C/E-G-Dm7-Em7-Fmaj7-Gsus4.
COAST_BELL_C = [
    (16, 0.0, 76), (16, 1.5, 72), (16, 2.7, 69),
    (17, 0.0, 69), (17, 1.25, 72), (17, 2.5, 76),
    (18, 0.5, 79), (18, 2.0, 76),
    (19, 0.0, 74), (19, 1.5, 71), (19, 2.6, 74),
    (20, 0.4, 77), (20, 1.75, 74), (20, 2.75, 72),
    (21, 0.0, 76), (21, 1.5, 71), (21, 2.6, 67),
    (22, 0.5, 72), (22, 1.6, 76), (22, 2.7, 74),
    (23, 0.0, 74), (23, 1.5, 72), (23, 2.75, 67),
]
# Flowing 3/4 guzheng phrases: tide-like sustains, gentle dyads (叠音) and connective notes.
COAST_GUZHENG_B = [
    (8, 0.0, (67, 76), 5.8, 0.0, 0.80, 0.10),
    (8, 2.0, 79, 4.0, 0.0, 0.72, 0.0),
    (9, 0.8, 71, 2.2, 0.0, 0.50, 0.0),
    (9, 2.0, 74, 2.2, 0.0, 0.44, 0.0),
    (10, 0.0, (65, 69, 72), 2.8, 0.0, 0.82, 0.10),
    (10, 2.0, (67, 79), 4.5, 0.0, 0.88, 0.09),
    (11, 0.9, 72, 2.0, 0.0, 0.50, 0.0),
    (11, 2.2, 76, 2.2, 0.0, 0.44, 0.0),
    (12, 0.5, 65, 2.3, 0.0, 0.70, 0.0),
    (12, 2.0, (69, 81), 4.2, 0.0, 0.82, 0.09),
    (13, 0.8, 72, 2.0, 0.0, 0.48, 0.0),
    (13, 2.1, 76, 2.2, 0.0, 0.42, 0.0),
    (14, 0.5, (60, 72), 5.0, 0.0, 0.76, 0.09),
    (14, 2.1, 69, 2.4, 0.0, 0.44, 0.0),
    (15, 2.0, (67, 74, 79), 4.5, 0.0, 0.62, 0.11),
]
COAST_GUZHENG_GLISS = [60, 64, 67, 72, 76]
# Loop hand-off: closing G phrase (G-C | B-D) rings into the opening Cmaj7 guzheng E5.
COAST_GUZHENG_OPEN = [
    (0, 0.0, 76, 5.0, 0.0, 0.60, 0.0),
]
COAST_GUZHENG_CLOSE = [
    (30, 0.4, 67, 2.4, 0.0, 0.56, 0.0),
    (30, 1.45, 72, 2.6, 0.0, 0.50, 0.0),
    (31, 0.35, 71, 2.2, 0.0, 0.52, 0.0),
    (31, 1.35, 74, 3.6, 0.0, 0.55, 0.0),
]


class Score:
    """Pitched/percussion event list: written to MIDI first, then rendered to audio."""

    def __init__(self, name: str, bpm: float, beats_per_bar: int, bars: int, key: str):
        self.name = name
        self.bpm = bpm
        self.beats_per_bar = beats_per_bar
        self.bars = bars
        self.key = key
        self.events = []

    def add(self, inst: str, bar: int, beat: float, dur: float, midi: int,
            amp: float, vel: float = 0.8, pan: float = 0.0, **extra):
        self.events.append(dict(inst=inst, start=bar * self.beats_per_bar + beat,
                                dur=dur, midi=int(midi), amp=float(amp),
                                vel=float(vel), pan=float(pan), **extra))

    def add_abs(self, inst: str, start: float, dur: float, midi: int,
                amp: float, vel: float = 0.8, pan: float = 0.0, **extra):
        self.events.append(dict(inst=inst, start=float(start), dur=float(dur),
                                midi=int(midi), amp=float(amp), vel=float(vel),
                                pan=float(pan), **extra))


BOSS_TRANSPOSE = 3


def transpose_score(score: Score, semitones: int) -> Score:
    """Raise/lower all pitched events; drum/shaker placeholder notes stay untouched."""
    for ev in score.events:
        if ev["inst"] not in ("hand_drum", "shaker"):
            ev["midi"] = int(ev["midi"] + semitones)
    return score


def add_guzheng_score(score: Score, notes, gain: float, pan: float, seed: int):
    """Append guzheng notes (single/dyad/chord, optional press-bend) with gentle humanization."""
    import numpy as _np
    rng = _np.random.default_rng(seed + 991)
    for i, item in enumerate(notes):
        bar, beat, pitch, dur_beats = item[:4]
        bend = item[4] if len(item) > 4 else 0.0
        vel = item[5] if len(item) > 5 else 1.0
        # Tight 叠音 roll (max ~60 ms for a triad) avoids audible flam/delay.
        roll_s = min(0.030, item[6] if len(item) > 6 else 0.030)
        pitches = pitch if isinstance(pitch, (tuple, list)) else (pitch,)
        # Proportional natural ring: short notes are not stretched, long notes retain tail.
        seconds = min(8.5, max(1.6, dur_beats * (60.0 / score.bpm) + 0.9))
        base_offset = rng.uniform(-0.008, 0.008)
        count = len(pitches)
        for j, midi in enumerate(pitches):
            is_top = j == count - 1
            vib = 0.016 if is_top and dur_beats >= 3.0 and bend == 0.0 else 0.0
            note_bend = bend if is_top else 0.0
            note_vel = vel * (1.0 if is_top else (0.68 + 0.08 * (j / max(1, count - 1))))
            offset_s = base_offset + j * roll_s + (0.0 if j == 0 else rng.uniform(-0.004, 0.004))
            note_pan = float(_np.clip(
                pan + (0.0 if count == 1 else -0.11 + 0.22 * (j / (count - 1))) + 0.05 * _np.sin(i * 1.7 + seed),
                -0.48, 0.48))
            score.add("guzheng", bar, beat, dur_beats, midi, gain * note_vel, vel=note_vel,
                      pan=note_pan, bend=note_bend, vibrato=vib, seconds=seconds,
                      offset=offset_s, seed=seed + i * 17 + j * 5)


def add_guzheng_gliss_score(score: Score, end_abs_beat: float, midis, span_beats: float,
                            gain: float, pan_from: float = -0.38, pan_to: float = 0.38, seed: int = 0):
    count = len(midis)
    if count == 0:
        return
    step = span_beats / count
    for i, midi in enumerate(midis):
        beat_pos = end_abs_beat - span_beats + i * step
        pan = pan_from + (pan_to - pan_from) * (i / max(1, count - 1))
        swell = 0.68 + 0.32 * np.sin(np.pi * (i + 0.5) / count)
        score.add_abs("guzheng", beat_pos, 2.2, midi, gain * swell, vel=0.72,
                      pan=pan, seconds=2.6, seed=seed + i * 7)


MIDI_INSTRUMENTS = {
    "pad": (0, 89), "bass": (1, 32), "pluck": (2, 45), "bell": (3, 10),
    "marimba": (4, 12), "harp": (5, 46), "guzheng": (6, 107),
    "hand_drum": (9, None), "shaker": (9, None),
}


def write_midi(score: Score, path):
    """Write the same event list as a Standard MIDI File before audio synthesis."""
    import mido
    mid = mido.MidiFile(type=1, ticks_per_beat=480)
    meta = mido.MidiTrack()
    mid.tracks.append(meta)
    meta.append(mido.MetaMessage("track_name", name=f"{score.name} {'C' if score.key == 'C' else score.key} {score.bpm:g}bpm", time=0))
    meta.append(mido.MetaMessage("set_tempo", tempo=int(round(60_000_000 / score.bpm)), time=0))
    meta.append(mido.MetaMessage("time_signature", numerator=score.beats_per_bar, denominator=4, time=0))
    groups = {}
    for ev in score.events:
        groups.setdefault(ev["inst"], []).append(ev)
    for inst, events in groups.items():
        ch, prog = MIDI_INSTRUMENTS[inst]
        tr = mido.MidiTrack()
        mid.tracks.append(tr)
        tr.append(mido.MetaMessage("track_name", name=inst, time=0))
        if prog is not None:
            tr.append(mido.Message("program_change", program=prog, channel=ch, time=0))
        msgs = []
        for ev in events:
            note = 36 if inst == "hand_drum" else 70 if inst == "shaker" else ev["midi"]
            offset_beats = ev.get("offset", 0.0) * score.bpm / 60.0
            on_tick = max(0, int(round((ev["start"] + offset_beats) * 480)))
            off_beats = 0.25 if inst in ("hand_drum", "shaker") else max(0.25, ev["dur"])
            off_tick = on_tick + int(round(off_beats * 480))
            vel = max(1, min(127, int(round(ev.get("vel", 0.8) * 112))))
            msgs.append((on_tick, 1, note, vel))
            msgs.append((off_tick, 0, note, 0))
        msgs.sort(key=lambda m: (m[0], m[1]))
        last = 0
        for tick, on, note, vel in msgs:
            delta = tick - last
            last = tick
            if on:
                tr.append(mido.Message("note_on", note=note, velocity=vel, channel=ch, time=delta))
            else:
                tr.append(mido.Message("note_off", note=note, velocity=0, channel=ch, time=delta))
    path.parent.mkdir(parents=True, exist_ok=True)
    mid.save(str(path))


# ---------------------------------------------------------------------------
# 萝莉湖畔 · 樱岸晨光：D major, 72 BPM, 4/4, 32 bars
#   A 0-7 / B 8-15 / C 变奏 16-23 / A' 24-31
# ---------------------------------------------------------------------------
def build_lake(boss: bool = False) -> Score:
    sc = Score("lake", 84.0 if boss else 72.0, 4, len(LAKE_PROGRESSION), "D")
    last = len(LAKE_PROGRESSION) - 1
    for bar, name in enumerate(LAKE_PROGRESSION):
        root, pad_tones, arp_tones = LAKE_CHORDS[name]
        sec = 0 if bar < 8 else 1 if bar < 16 else 2 if bar < 24 else 3
        pad_gain = (0.042, 0.036, 0.038, 0.044)[sec] * (1.08 if boss else 1.0)
        bright = 0.92 + 0.10 * sec + (0.08 if boss else 0.0)
        for i, midi in enumerate(pad_tones[:4]):
            sc.add("pad", bar, 0.0, 4.0, midi, pad_gain, vel=0.72,
                   pan=(-0.28, 0.22, -0.10, 0.26)[i], seed=bar * 17 + i,
                   bright=bright, overlap=0.65)
        if sec == 3:
            sc.add("pad", bar, 0.0, 4.0, pad_tones[3] + 12, 0.015 * (1.05 if boss else 1.0),
                   vel=0.55, pan=0.0, seed=bar * 23 + 90, bright=1.15, overlap=0.55)

        bass_gain = (0.145, 0.130, 0.138, 0.145)[sec] * (1.04 if boss else 1.0)
        sc.add("bass", bar, 0.0, 2.0, root, bass_gain, vel=0.86, seed=bar * 5)
        sc.add("bass", bar, 2.0, 1.8, root, bass_gain * 0.62, vel=0.66, seed=bar * 5 + 1)
        if boss:
            sc.add("bass", bar, 3.5, 0.42, root + 7, bass_gain * 0.40, vel=0.54, seed=bar * 5 + 2)

        if boss:
            if sec == 2:
                pattern = [0, 2, 1, 3, 2, 4, 1, 3]
                for step, index in enumerate(pattern):
                    acc = 0.90 if step in (0, 4) else 0.62 if step % 2 == 0 else 0.48
                    sc.add("pluck", bar, step * 0.5, 1.0, arp_tones[index], 0.037 * acc,
                           vel=acc, pan=-0.22 if step % 2 == 0 else 0.22,
                           seed=bar * 31 + step, seconds=1.25, bright=0.68)
            else:
                pattern = [0, 2, 1, 3, 4, 2, 3, 1]
                for step, index in enumerate(pattern):
                    acc = 0.90 if step in (0, 4) else 0.62 if step % 2 == 0 else 0.48
                    sc.add("pluck", bar, step * 0.5, 1.0, arp_tones[index], 0.033 * acc,
                           vel=acc, pan=-0.22 if step % 2 == 0 else 0.22,
                           seed=bar * 31 + step, seconds=1.25, bright=0.68)
        elif sec == 2:
            for step, (beat, index) in enumerate(LAKE_PLUCK_C):
                acc = 0.90 if step in (0, 3) else 0.62 if step % 2 == 0 else 0.48
                sc.add("pluck", bar, beat, 1.0, arp_tones[index], 0.034 * acc,
                       vel=acc, pan=-0.22 if step % 2 == 0 else 0.22,
                       seed=bar * 31 + step, seconds=1.25, bright=0.68)
        else:
            pattern = (0, 1, 2, 3) if sec == 0 else (0, 2, 1, 3)
            beats = (0.0, 1.0, 2.0) if bar == last else (0.0, 1.0, 2.0, 3.0)
            chord_gain = 0.054 if sec == 0 else 0.050 if sec == 1 else 0.058
            for idx, beat in enumerate(beats):
                acc = 1.0 if idx == 0 else 0.78 if idx == 2 else 0.68
                sc.add("pluck", bar, beat, 1.0, arp_tones[pattern[idx]], chord_gain * acc,
                       vel=acc, pan=-0.22 if idx % 2 == 0 else 0.22,
                       seed=bar * 31 + idx, seconds=1.65, bright=0.72)

    gain_scale = 1.08 if boss else 1.0
    for notes, gain in ((LAKE_BELL_A, 0.165), (LAKE_BELL_B, 0.120), (LAKE_BELL_C, 0.118),
                        (LAKE_BELL_A2, 0.150), (LAKE_BELL_LOOP, 0.140)):
        for bar, beat, midi in notes:
            sc.add("bell", bar, beat, 1.5, midi, gain * gain_scale, vel=0.82,
                   pan=0.16 * np.sin(midi * 0.31), seed=bar * 29 + midi, seconds=2.45)
    for bar, beat, midi, pan in ((25, 3.5, 86, 0.36), (29, 3.5, 90, -0.36)):
        sc.add("bell", bar, beat, 1.2, midi, 0.022 * gain_scale, vel=0.48, pan=pan,
               seed=bar * 7 + midi, seconds=1.8)

    if boss:
        for bar in range(len(LAKE_PROGRESSION)):
            sc.add("hand_drum", bar, 0.0, 0.5, 36, 0.062, vel=0.82, pan=0.0, seed=bar * 3, pitch=78.0)
            sc.add("hand_drum", bar, 1.5, 0.5, 36, 0.024, vel=0.52, pan=0.0, seed=bar * 3 + 1, pitch=82.0)
            sc.add("hand_drum", bar, 2.5, 0.5, 36, 0.044, vel=0.68, pan=0.0, seed=bar * 3 + 2, pitch=78.0)
            sc.add("hand_drum", bar, 3.5, 0.5, 36, 0.025, vel=0.54, pan=0.0, seed=bar * 3 + 3, pitch=84.0)
            for step, beat in enumerate((0.5, 1.5, 2.5, 3.5)):
                sc.add("shaker", bar, beat, 0.25, 70, 0.015, vel=0.56,
                       pan=0.26 if step % 2 else -0.26, seed=bar * 16 + step)
        transpose_score(sc, BOSS_TRANSPOSE)
    return sc


# ---------------------------------------------------------------------------
# 枫叶溪谷 · 枫溪流韵：E minor/G major, 88 BPM, 4/4, 24 bars
# ---------------------------------------------------------------------------
def build_creek(boss: bool = False) -> Score:
    sc = Score("creek", 100.0 if boss else 88.0, 4, len(CREEK_PROGRESSION), "G")
    last = len(CREEK_PROGRESSION) - 1
    for bar, name in enumerate(CREEK_PROGRESSION):
        root, pad_tones, arp_tones = CREEK_CHORDS[name]
        sec = 0 if bar < 8 else 1 if bar < 16 else 2
        pad_gain = (0.036, 0.032, 0.038)[sec] * (1.05 if boss else 1.0)
        bright = 1.0 + 0.12 * sec + (0.06 if boss else 0.0)
        for i, midi in enumerate(pad_tones[:4]):
            sc.add("pad", bar, 0.0, 4.0, midi, pad_gain, vel=0.70,
                   pan=(-0.26, 0.24, -0.10, 0.22)[i], seed=bar * 13 + i + 200,
                   bright=bright, overlap=0.55)
        if sec == 2:
            sc.add("pad", bar, 0.0, 4.0, pad_tones[3] + 12, 0.014, vel=0.52, pan=0.0,
                   seed=bar * 29 + 240, bright=1.2, overlap=0.50)

        sc.add("bass", bar, 0.0, 1.6, root, 0.140, vel=0.84, seed=bar * 5)
        sc.add("bass", bar, 2.0, 1.2, root, 0.100, vel=0.64, seed=bar * 5 + 1)
        if (sec == 2 and bar < last) or (boss and bar < last):
            sc.add("bass", bar, 3.5, 0.45, root + 7, 0.055 if sec == 2 else 0.046,
                   vel=0.52, seed=bar * 5 + 2)

        pattern = (pattern_a_creek() if bar < 8 else pattern_b_creek() if bar < 16 else pattern_c_creek())
        use_eighths = bar < 8 or bar == last
        steps = [0, 2, 4, 6, 8, 10, 12, 14] if use_eighths else range(16)
        m_gain = (0.090 if bar < 4 else 0.080 if bar < 8 else 0.078 if sec == 1 else (0.082 if bar == last else 0.092))
        if boss:
            m_gain += 0.011
        pan_span = 0.28 if bar < 8 else 0.24 if sec == 1 else 0.34
        for step in steps:
            midi = arp_tones[pattern[step]]
            acc = 1.0 if step in (0, 4, 8, 12) else 0.66 if step % 2 == 0 else 0.48
            sc.add("marimba", bar, step * 0.25, 0.5, midi, m_gain * acc, vel=acc,
                   pan=pan_span * np.sin(step * 0.8 + bar * 0.6), seed=bar * 100 + step, seconds=0.95)

        if bar >= 4:
            for idx, beat in enumerate((0.0, 2.0)):
                midi = arp_tones[(idx * 2 + bar % 2) % len(arp_tones)]
                amp = 0.048 * (1.0 if idx == 0 else 0.78) * (1.08 if boss else 1.0)
                sc.add("pluck", bar, beat, 1.0, midi, amp, vel=0.70 if idx == 0 else 0.56,
                       pan=-0.20 if idx == 0 else 0.20, seed=bar * 37 + idx, seconds=1.35, bright=0.72)

        if bar < last and (boss or bar >= 4):
            for step in (2, 6, 10, 14):
                sc.add("shaker", bar, step * 0.25, 0.25, 70, 0.024 if boss else 0.018,
                       vel=0.54 if boss else 0.45, pan=0.30 if step in (6, 14) else -0.30, seed=bar * 16 + step)
        if bar < last and (boss or (bar >= 4 and sec > 0)):
            hits = ((0.0, 0.072 if boss else 0.048, 78.0 if boss else 88.0),
                    (1.5, 0.030, 82.0),
                    (2.5, 0.052 if boss else 0.030, 78.0 if boss else 88.0),
                    (3.5, 0.028, 84.0)) if boss else ((0.0, 0.048, 88.0), (2.5, 0.030, 88.0))
            for beat, gain, pitch in hits:
                sc.add("hand_drum", bar, beat, 0.5, 36, gain, vel=0.78 if boss and beat == 0.0 else 0.52,
                       pan=0.0, seed=bar * 3 + int(beat * 10), pitch=pitch)

    gain_scale = 1.08 if boss else 1.0
    for bar, beat, midi in [(17, 3.0, 83), (19, 3.0, 86), (20, 3.5, 88), (22, 2.8, 88),
                            (23, 1.0, 86), (23, 2.2, 83), (23, 3.2, 83),
                            (0, 0.8, 88), (0, 2.3, 83), (1, 1.2, 86), (1, 2.6, 83),
                            (2, 1.0, 86), (2, 2.5, 83), (3, 1.5, 81), (3, 3.0, 86)]:
        gain = (0.046 if bar >= 16 else 0.038) * gain_scale
        sc.add("bell", bar, beat, 1.2, midi, gain, vel=0.72,
               pan=0.24 * np.sin(midi * 0.35 + bar * 0.7), seed=bar * 23 + midi, seconds=1.9)
    if boss:
        transpose_score(sc, BOSS_TRANSPOSE)
    return sc


def pattern_a_creek(): return [0, 2, 1, 3, 2, 4, 1, 2, 3, 2, 4, 3, 2, 1, 3, 2]
def pattern_b_creek(): return [0, 2, 4, 2, 1, 3, 5, 3, 2, 4, 3, 1, 2, 5, 4, 2]
def pattern_c_creek(): return [1, 2, 4, 2, 3, 4, 5, 4, 3, 2, 1, 2, 4, 3, 5, 4]


# ---------------------------------------------------------------------------
# 晴空海岸 · 灯塔与潮：C major, 72 BPM, 3/4, 32 bars
#   A 0-7 / B 8-15 / C 变奏 16-23 / A' 24-31
# ---------------------------------------------------------------------------
def build_coast(boss: bool = False) -> Score:
    sc = Score("coast", 84.0 if boss else 72.0, 3, len(COAST_PROGRESSION), "C")
    last = len(COAST_PROGRESSION) - 1
    for bar, name in enumerate(COAST_PROGRESSION):
        root, pad_tones, arp_tones = COAST_CHORDS[name]
        sec = 0 if bar < 8 else 1 if bar < 16 else 2 if bar < 24 else 3
        pad_gain = (0.040, 0.036, 0.038, 0.042)[sec] * (1.06 if boss else 1.0)
        bright = 0.95 + 0.12 * sec + (0.07 if boss else 0.0)
        for i, midi in enumerate(pad_tones[:4]):
            sc.add("pad", bar, 0.0, 3.0, midi, pad_gain, vel=0.70,
                   pan=(-0.28, 0.22, -0.10, 0.26)[i], seed=bar * 13 + i + 400,
                   bright=bright, overlap=0.70)
        if sec >= 1:
            sc.add("pad", bar, 0.0, 3.0, pad_tones[3] + 12, 0.014 * (1.1 if boss else 1.0),
                   vel=0.52, pan=0.0, seed=bar * 19 + 450, bright=1.18, overlap=0.60)

        sc.add("bass", bar, 0.0, 2.0, root, 0.140 * (1.05 if boss else 1.0), vel=0.84, seed=bar * 5)
        if sec > 0:
            sc.add("bass", bar, 2.0, 0.9, root, 0.062, vel=0.62, seed=bar * 5 + 1)
        if boss:
            sc.add("bass", bar, 2.5, 0.4, root + 7, 0.036, vel=0.50, seed=bar * 5 + 2)

        pattern = ((0, 2, 1, 3, 4, 3) if sec == 0 else
                   (0, 2, 1, 3, 4, 2) if sec == 1 else
                   (0, 2, 4, 1, 3, 5) if sec == 2 else
                   (0, 1, 2, 4, 3, 5))
        harp_gain = (0.090, 0.062, 0.078, 0.096)[sec] * (1.07 if boss else 1.0)
        for step in range(6):
            if bar < 2 and step == 5:
                continue
            acc = 0.96 if step == 0 else 0.64 if step in (2, 4) else 0.50
            sc.add("harp", bar, step * 0.5, 1.0, arp_tones[pattern[step]], harp_gain * acc,
                   vel=acc, pan=0.28 * np.sin(step * 1.0 + bar * 0.5),
                   seed=bar * 40 + step, seconds=2.2)

    gain_scale = 1.08 if boss else 1.0
    for bar, beat, midi in COAST_BELL_A:
        sc.add("bell", bar, beat, 1.5, midi, 0.155 * gain_scale, vel=0.84,
               pan=0.16 * np.sin(midi * 0.30), seed=bar * 29 + midi, seconds=2.8)
    for bar, beat, midi in COAST_BELL_C:
        sc.add("bell", bar, beat, 1.5, midi, 0.125 * gain_scale, vel=0.78,
               pan=0.16 * np.sin(midi * 0.31), seed=bar * 31 + midi, seconds=2.3)
    for bar, beat, midi in COAST_BELL_A2:
        sc.add("bell", bar, beat, 1.5, midi, 0.072 * gain_scale, vel=0.64,
               pan=0.26 * np.sin(midi * 0.33 + bar * 0.5), seed=bar * 37 + midi, seconds=2.3)

    add_guzheng_score(sc, COAST_GUZHENG_OPEN, 0.105, 0.04, 705)
    add_guzheng_score(sc, COAST_GUZHENG_B, 0.148, -0.06, 710)
    add_guzheng_gliss_score(sc, 8 * sc.beats_per_bar, COAST_GUZHENG_GLISS, 1.5, 0.018, seed=720)
    add_guzheng_score(sc, COAST_GUZHENG_CLOSE, 0.115, -0.02, 740)

    if boss:
        for bar in range(len(COAST_PROGRESSION)):
            sc.add("hand_drum", bar, 0.0, 0.5, 36, 0.068, vel=0.84, pan=0.0, seed=bar * 3, pitch=76.0)
            sc.add("hand_drum", bar, 1.0, 0.5, 36, 0.028, vel=0.54, pan=0.0, seed=bar * 3 + 1, pitch=82.0)
            sc.add("hand_drum", bar, 2.0, 0.5, 36, 0.046, vel=0.70, pan=0.0, seed=bar * 3 + 2, pitch=78.0)
            for step, beat in enumerate((0.5, 1.5, 2.5)):
                sc.add("shaker", bar, beat, 0.25, 70, 0.0145, vel=0.54,
                       pan=0.24 if step % 2 else -0.24, seed=bar * 17 + step)
        transpose_score(sc, BOSS_TRANSPOSE)
    return sc


TRACK_CFG = {
    "lake": dict(pad_overlap=0.65, ambience="air", reverb=0.21, seed=77, decay=3.4),
    "creek": dict(pad_overlap=0.55, ambience="water", reverb=0.18, seed=91, decay=3.6),
    "coast": dict(pad_overlap=0.70, ambience="waves", reverb=0.23, seed=113, decay=3.2),
}


def synthesize(score: Score, cfg: dict) -> np.ndarray:
    beat = 60.0 / score.bpm
    n = int(round(score.bars * score.beats_per_bar * beat * SR))
    dry = np.zeros((n, 2), dtype=np.float64)
    for ev in score.events:
        inst = ev["inst"]
        start = int(round((ev["start"] * beat + ev.get("offset", 0.0)) * SR))
        midi = ev["midi"]
        amp = ev["amp"]
        pan = ev.get("pan", 0.0)
        if inst == "pad":
            voice = warm_pad(midi, ev["dur"] * beat + ev.get("overlap", cfg["pad_overlap"]),
                             seed=ev.get("seed", 0), bright=ev.get("bright", 1.0))
        elif inst == "bass":
            voice = bass_voice(midi, ev["dur"] * beat + 0.06)
        elif inst == "pluck":
            voice = pluck(midi, ev.get("seconds", 1.65), ev.get("bright", 0.72))
        elif inst == "bell":
            voice = bell(midi, ev.get("seconds", 2.4))
        elif inst == "marimba":
            voice = marimba(midi, ev.get("seconds", 0.95), seed=ev.get("seed", 0))
        elif inst == "harp":
            voice = harp(midi, ev.get("seconds", 2.2))
        elif inst == "guzheng":
            voice = guzheng(midi, ev.get("seconds", 2.4), seed=ev.get("seed", 0),
                            bend=ev.get("bend", 0.0), vibrato=ev.get("vibrato", 0.0))
        elif inst == "hand_drum":
            voice = hand_drum(seed=ev.get("seed", 0), pitch=ev.get("pitch", 88.0))
        elif inst == "shaker":
            voice = shaker(seed=ev.get("seed", 0))
        else:
            continue
        add(dry, start, voice, pan, amp)

    t = np.arange(n) / SR
    dur = n / SR
    if cfg["ambience"] == "air":
        air = filtered_noise(n, lambda f: np.exp(-((f - 2800) / 1400) ** 2) + 0.45 * np.exp(-((f - 750) / 420) ** 2), 31)
        swell = 0.58 + 0.42 * np.sin(TAU * 3 * t / dur + 0.5)
        dry[:, 0] += air * swell * 0.012
        dry[:, 1] += np.roll(air, 173) * swell * 0.012
    elif cfg["ambience"] == "water":
        water = filtered_noise(n, lambda f: np.exp(-((f - 4200) / 1900) ** 2) + 0.35 * np.exp(-((f - 1100) / 500) ** 2), 41)
        ripple = 0.58 + 0.26 * np.sin(TAU * 16 * t / dur + 0.7) + 0.16 * np.sin(TAU * 37 * t / dur + 1.9)
        dry[:, 0] += water * ripple * 0.018
        dry[:, 1] += np.roll(water, 211) * ripple * 0.018
    else:
        wave_l = filtered_noise(n, lambda f: np.exp(-((f - 600) / 480) ** 2) + 0.55 * np.exp(-((f - 1800) / 1100) ** 2), 51)
        wave_r = filtered_noise(n, lambda f: np.exp(-((f - 680) / 520) ** 2) + 0.55 * np.exp(-((f - 1900) / 1200) ** 2), 52)
        wave_env = 0.40 + 0.40 * (0.5 + 0.5 * np.sin(TAU * 4 * t / dur - 1.1)) ** 2 + \
                   0.20 * (0.5 + 0.5 * np.sin(TAU * 7 * t / dur + 0.6)) ** 2
        dry[:, 0] += wave_l * wave_env * (0.023 + 0.004 * (t / dur))
        dry[:, 1] += wave_r * wave_env * (0.023 + 0.004 * (t / dur))
    return apply_reverb(dry, cfg["reverb"], seed=cfg["seed"], decay=cfg["decay"])


def main():
    root = Path(__file__).resolve().parents[1]
    midi_dir = root / "docs/1.0.1/midi"
    plans = [
        ("lake", "fishing_bgm_lake.mp3", build_lake(False), build_lake(True), TRACK_CFG["lake"]),
        ("creek", "fishing_bgm_creek.mp3", build_creek(False), build_creek(True), TRACK_CFG["creek"]),
        ("coast", "fishing_bgm_coast.mp3", build_coast(False), build_coast(True), TRACK_CFG["coast"]),
    ]
    # MIDI first, audio second: both normal and boss-time variants are written to .mid
    # before any synthesis runs, then rendered from the same event lists.
    for name, filename, normal, boss, cfg in plans:
        stem = Path(filename).stem
        write_midi(normal, midi_dir / f"{stem}.mid")
        write_midi(boss, midi_dir / f"{stem}_boss.mid")
        print(f"wrote MIDI {stem}.mid + {stem}_boss.mid ({normal.bpm:g}/{boss.bpm:g} BPM, {normal.bars} bars)")
    for name, filename, normal, boss, cfg in plans:
        write_track(filename, synthesize(normal, cfg))
        write_track(filename.replace(".mp3", "_boss.mp3"), synthesize(boss, cfg))


if __name__ == "__main__":
    main()
