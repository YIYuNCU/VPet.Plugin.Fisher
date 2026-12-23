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
    "Dmaj7", "Bm7", "Gmaj7", "A7sus4", "F#m7", "Bm7", "Em7", "A7",
]
LAKE_BELL_A = [
    (0, 0.0, 74), (0, 2.0, 78), (1, 1.0, 76), (1, 3.0, 74),
    (2, 0.0, 71), (2, 2.0, 74), (3, 1.0, 69), (3, 3.0, 76),
    (4, 0.0, 73), (4, 2.0, 78), (5, 1.0, 76), (5, 3.0, 74),
    (6, 0.0, 71), (6, 1.5, 74), (6, 3.0, 76), (7, 1.0, 74), (7, 3.0, 69),
]
LAKE_BELL_A2 = [
    (16, 0.0, 78), (16, 2.0, 81), (17, 1.0, 78), (17, 2.6, 74),
    (18, 0.0, 74), (18, 2.0, 79), (19, 1.0, 76), (19, 3.0, 73),
]
# Closing phrase: A7 pickup (C#5) resolves into the opening D5 motif across the loop.
LAKE_BELL_LOOP = [
    (20, 0.5, 73), (20, 2.0, 69),
    (21, 0.5, 71), (21, 2.0, 74),
    (22, 0.5, 76), (22, 2.0, 71),
    (23, 0.5, 69), (23, 1.5, 76), (23, 2.5, 73),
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



def render_lake() -> np.ndarray:
    song = Song(72.0, 4, len(LAKE_PROGRESSION))

    for bar, name in enumerate(LAKE_PROGRESSION):
        root, pad_tones, arp_tones = LAKE_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        # Clean four-voice pad with short overlap so chord changes stay crisp.
        core_pad = pad_tones[:4]
        pad_gain = 0.042 if section == 0 else 0.036 if section == 1 else 0.044
        for i, midi in enumerate(core_pad):
            voice = warm_pad(midi, bar_len + 0.65, seed=bar * 17 + i, bright=0.92 + 0.10 * section)
            pan = (-0.28, 0.22, -0.10, 0.26)[i]
            add(song.dry, bar_start, voice, pan, gain=pad_gain)
        if section == 2:
            # One soft upper octave voice for subtle A' warmth without mud.
            voice = warm_pad(core_pad[-1] + 12, bar_len + 0.55, seed=bar * 23 + 90, bright=1.15)
            add(song.dry, bar_start, voice, 0.0, gain=0.015)

        bass = bass_voice(root, 2.0 * song.beat + 0.12)
        bass_gain = 0.145 if section != 1 else 0.130
        add(song.dry, bar_start, bass, 0.0, gain=bass_gain)
        add(song.dry, song.sample(bar, 2.0), bass_voice(root, 1.8 * song.beat), 0.0, gain=bass_gain * 0.62)

        # Gentle quarter-note broken chords across all sections, leaving room for the bell lead.
        pattern = (0, 1, 2, 3) if section == 0 else (0, 2, 1, 3)
        beats = (0.0, 1.0, 2.0) if bar == len(LAKE_PROGRESSION) - 1 else (0.0, 1.0, 2.0, 3.0)
        chord_gain = 0.054 if section == 0 else 0.050 if section == 1 else 0.058
        for idx, beat in enumerate(beats):
            midi = arp_tones[pattern[idx]]
            acc = 1.0 if idx == 0 else 0.78 if idx == 2 else 0.68
            pan = -0.22 if idx % 2 == 0 else 0.22
            add(song.dry, song.sample(bar, beat), pluck(midi, 1.65, 0.72),
                pan, gain=chord_gain * acc)

    # Clear single lead per section: A bells -> B bells with slightly fuller arpeggio -> A' reprise.
    for bar, beat, midi in LAKE_BELL_A:
        pan = 0.16 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.6), pan, gain=0.165)
    for bar, beat, midi in LAKE_BELL_B:
        pan = 0.16 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.4), pan, gain=0.120)
    for bar, beat, midi in LAKE_BELL_A2:
        pan = 0.16 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.5), pan, gain=0.150)
    for bar, beat, midi in LAKE_BELL_LOOP:
        pan = 0.16 * np.sin(midi * 0.31)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.5), pan, gain=0.140)

    # Only two delicate spring chimes in open breathing spaces during A' (no guzheng in Lake).
    for bar, beat, midi, pan in ((17, 3.5, 86, 0.36), (21, 3.5, 90, -0.36)):
        add(song.dry, song.sample(bar, beat), bell(midi, 1.8), pan, gain=0.022)

    # Soft lakeside air with a slow circular swell.
    air = filtered_noise(song.n, lambda f: np.exp(-((f - 2800) / 1400) ** 2) + 0.45 * np.exp(-((f - 750) / 420) ** 2), 31)
    t = np.arange(song.n) / SR
    swell = 0.58 + 0.42 * np.sin(TAU * 3 * t / (song.n / SR) + 0.5)
    song.dry[:, 0] += air * swell * 0.012
    song.dry[:, 1] += np.roll(air, 173) * swell * 0.012
    return apply_reverb(song.dry, 0.21, seed=77, decay=3.4)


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


def render_creek() -> np.ndarray:
    song = Song(88.0, 4, len(CREEK_PROGRESSION))

    for bar, name in enumerate(CREEK_PROGRESSION):
        root, pad_tones, arp_tones = CREEK_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        # Clean four-voice pad with short overlap so chord changes stay distinct.
        core_pad = pad_tones[:4]
        pad_gain = 0.036 if section == 0 else 0.032 if section == 1 else 0.038
        for i, midi in enumerate(core_pad):
            voice = warm_pad(midi, bar_len + 0.55, seed=bar * 13 + i + 200, bright=1.0 + 0.12 * section)
            pan = (-0.26, 0.24, -0.10, 0.22)[i]
            add(song.dry, bar_start, voice, pan, gain=pad_gain)
        if section == 2:
            voice = warm_pad(core_pad[-1] + 12, bar_len + 0.50, seed=bar * 29 + 240, bright=1.2)
            add(song.dry, bar_start, voice, 0.0, gain=0.014)

        add(song.dry, bar_start, bass_voice(root, 1.6 * song.beat), 0.0, gain=0.140)
        add(song.dry, song.sample(bar, 2.0), bass_voice(root, 1.2 * song.beat), 0.0, gain=0.100)
        if section == 2 and bar < len(CREEK_PROGRESSION) - 1:
            add(song.dry, song.sample(bar, 3.5), bass_voice(root + 7, 0.45 * song.beat), 0.0, gain=0.055)

        # Flowing marimba stream carries the middle sections without guzheng.
        pattern_a = [0, 2, 1, 3, 2, 4, 1, 2, 3, 2, 4, 3, 2, 1, 3, 2]
        pattern_b = [0, 2, 4, 2, 1, 3, 5, 3, 2, 4, 3, 1, 2, 5, 4, 2]
        pattern_c = [1, 2, 4, 2, 3, 4, 5, 4, 3, 2, 1, 2, 4, 3, 5, 4]
        pattern = pattern_a if bar < 8 else pattern_b if bar < 16 else pattern_c
        last_bar = bar == len(CREEK_PROGRESSION) - 1
        use_eighths = bar < 8 or last_bar
        steps = [0, 2, 4, 6, 8, 10, 12, 14] if use_eighths else range(16)
        m_gain = 0.090 if bar < 4 else 0.080 if bar < 8 else 0.078 if section == 1 else (0.082 if last_bar else 0.092)
        pan_span = 0.28 if bar < 8 else 0.24 if section == 1 else 0.34
        for step in steps:
            midi = arp_tones[pattern[step]]
            acc = 1.0 if step in (0, 4, 8, 12) else 0.66 if step % 2 == 0 else 0.48
            pan = pan_span * np.sin(step * 0.8 + bar * 0.6)
            add(song.dry, song.sample(bar, step * 0.25), marimba(midi, 0.95, seed=bar * 100 + step),
                pan, gain=m_gain * acc)

        # Gentle half-bar plucked chord anchor (no busy 8ths fighting the marimba).
        if bar >= 4:
            for idx, beat in enumerate((0.0, 2.0)):
                midi = arp_tones[(idx * 2 + bar % 2) % len(arp_tones)]
                add(song.dry, song.sample(bar, beat), pluck(midi, 1.35, 0.72),
                    -0.20 if idx == 0 else 0.20, gain=0.048 * (1.0 if idx == 0 else 0.78))

        # Light hand percussion: soft shaker on off-beats (bars 4-22), warm drum in B/A'.
        if 4 <= bar < len(CREEK_PROGRESSION) - 1:
            for step in (2, 6, 10, 14):
                add(song.dry, song.sample(bar, step * 0.25), shaker(seed=bar * 16 + step),
                    0.30 if step in (6, 14) else -0.30, gain=0.018)
            if section > 0:
                for beat, gain in ((0.0, 0.048), (2.5, 0.030)):
                    add(song.dry, song.sample(bar, beat), hand_drum(seed=bar * 3 + int(beat * 10), pitch=88.0),
                        0.0, gain=gain)

    # Answer bells carry A' and resolve across the loop into bars 0-3.
    for bar, beat, midi in [(17, 3.0, 83), (19, 3.0, 86), (20, 3.5, 88), (22, 2.8, 88),
                            (23, 1.0, 86), (23, 2.2, 83), (23, 3.2, 83),
                            (0, 0.8, 88), (0, 2.3, 83), (1, 1.2, 86), (1, 2.6, 83),
                            (2, 1.0, 86), (2, 2.5, 83), (3, 1.5, 81), (3, 3.0, 86)]:
        pan = 0.24 * np.sin(midi * 0.35 + bar * 0.7)
        bell_gain = 0.046 if bar >= 16 else 0.038
        add(song.dry, song.sample(bar, beat), bell(midi, 1.9), pan, gain=bell_gain)

    # Flowing stream: higher-filtered circular noise with gentle ripple cycles.
    water = filtered_noise(song.n, lambda f: np.exp(-((f - 4200) / 1900) ** 2) + 0.35 * np.exp(-((f - 1100) / 500) ** 2), 41)
    t = np.arange(song.n) / SR
    dur = song.n / SR
    ripple = 0.58 + 0.26 * np.sin(TAU * 16 * t / dur + 0.7) + 0.16 * np.sin(TAU * 37 * t / dur + 1.9)
    song.dry[:, 0] += water * ripple * 0.018
    song.dry[:, 1] += np.roll(water, 211) * ripple * 0.018
    return apply_reverb(song.dry, 0.18, seed=91, decay=3.6)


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
    "Cmaj7", "Am7", "Fmaj7", "G", "Em7", "Fmaj7", "Gsus4", "G",
]
COAST_BELL_A = [
    (0, 0.0, 76), (0, 2.0, 79), (1, 1.0, 76), (1, 2.5, 72),
    (2, 0.0, 69), (2, 2.0, 72), (3, 1.0, 74), (3, 2.5, 67),
    (4, 0.0, 76), (4, 2.0, 79), (5, 0.0, 71), (5, 2.0, 76),
    (6, 1.0, 72), (6, 2.5, 69), (7, 0.5, 74), (7, 2.0, 67),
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
COAST_GUZHENG_GLISS = [60, 62, 64, 67, 69, 72, 74, 76, 79, 81, 84, 86, 88]
# Loop hand-off: closing G phrase (G-C | B-D) rings into the opening Cmaj7 guzheng E5.
COAST_GUZHENG_OPEN = [
    (0, 0.0, 76, 5.0, 0.0, 0.60, 0.0),
]
COAST_GUZHENG_CLOSE = [
    (22, 0.4, 67, 2.4, 0.0, 0.56, 0.0),
    (22, 1.45, 72, 2.6, 0.0, 0.50, 0.0),
    (23, 0.35, 71, 2.2, 0.0, 0.52, 0.0),
    (23, 1.35, 74, 3.6, 0.0, 0.55, 0.0),
]


def render_coast() -> np.ndarray:
    song = Song(72.0, 3, len(COAST_PROGRESSION))

    for bar, name in enumerate(COAST_PROGRESSION):
        root, pad_tones, arp_tones = COAST_CHORDS[name]
        section = 0 if bar < 8 else 1 if bar < 16 else 2
        bar_start = song.sample(bar)
        bar_len = song.bar_seconds

        # Clean four-voice pad with shorter overlap for lucid 3/4 harmony.
        core_pad = pad_tones[:4]
        pad_gain = 0.040 if section == 0 else 0.036 if section == 1 else 0.042
        for i, midi in enumerate(core_pad):
            voice = warm_pad(midi, bar_len + 0.70, seed=bar * 13 + i + 400, bright=0.95 + 0.12 * section)
            pan = (-0.28, 0.22, -0.10, 0.26)[i]
            add(song.dry, bar_start, voice, pan, gain=pad_gain)
        if section >= 1:
            voice = warm_pad(core_pad[-1] + 12, bar_len + 0.60, seed=bar * 19 + 450, bright=1.18)
            add(song.dry, bar_start, voice, 0.0, gain=0.014)

        # Clean 3/4 waltz bass: steady downbeat + light beat 2 in B/A'.
        add(song.dry, bar_start, bass_voice(root, 2.0 * song.beat), 0.0, gain=0.140)
        if section > 0:
            add(song.dry, song.sample(bar, 2.0), bass_voice(root, 0.9 * song.beat), 0.0, gain=0.062)

        # Graceful 3/4 harp roll; retreats beneath guzheng in B.
        pattern = (0, 2, 1, 3, 4, 3) if section == 0 else \
                  (0, 2, 1, 3, 4, 2) if section == 1 else \
                  (0, 1, 2, 4, 3, 5)
        harp_gain = 0.090 if section == 0 else 0.062 if section == 1 else 0.096
        for step in range(6):
            if bar < 2 and step == 5:
                continue
            midi = arp_tones[pattern[step]]
            acc = 0.96 if step == 0 else 0.64 if step in (2, 4) else 0.50
            pan = 0.28 * np.sin(step * 1.0 + bar * 0.5)
            add(song.dry, song.sample(bar, step * 0.5), harp(midi, 2.2),
                pan, gain=harp_gain * acc)

    # Section A: lighthouse bell lead.
    for bar, beat, midi in COAST_BELL_A:
        pan = 0.16 * np.sin(midi * 0.3)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.8), pan, gain=0.155)

    # Section A': lighthouse sparkle melody descends B5-G5-D5 into opening E5-G5 on Cmaj7.
    for bar, beat, midi in [(16, 1.5, 84), (17, 2.0, 88), (18, 1.5, 86), (19, 2.0, 88),
                            (20, 1.0, 84), (20, 2.3, 81),
                            (21, 0.8, 84), (21, 2.2, 81),
                            (22, 0.9, 79), (22, 2.0, 81),
                            (23, 0.5, 83), (23, 1.4, 79), (23, 2.3, 74)]:
        pan = 0.26 * np.sin(midi * 0.33 + bar * 0.5)
        add(song.dry, song.sample(bar, beat), bell(midi, 2.3), pan, gain=0.072)

    add_guzheng_phrase(song, COAST_GUZHENG_OPEN, gain=0.105, pan=0.04, seed=705)
    add_guzheng_phrase(song, COAST_GUZHENG_B, gain=0.148, pan=-0.06, seed=710)
    add_guzheng_gliss(song, 8 * song.beats_per_bar, COAST_GUZHENG_GLISS, 0.9, gain=0.016, seed=720)
    add_guzheng_phrase(song, COAST_GUZHENG_CLOSE, gain=0.115, pan=-0.02, seed=740)

    # Ocean waves: gentle broad circular swells with decorrelated stereo noise.
    wave_l = filtered_noise(song.n, lambda f: np.exp(-((f - 600) / 480) ** 2) + 0.55 * np.exp(-((f - 1800) / 1100) ** 2), 51)
    wave_r = filtered_noise(song.n, lambda f: np.exp(-((f - 680) / 520) ** 2) + 0.55 * np.exp(-((f - 1900) / 1200) ** 2), 52)
    t = np.arange(song.n) / SR
    dur = song.n / SR
    wave_env = 0.40 + 0.40 * (0.5 + 0.5 * np.sin(TAU * 4 * t / dur - 1.1)) ** 2 + \
               0.20 * (0.5 + 0.5 * np.sin(TAU * 7 * t / dur + 0.6)) ** 2
    song.dry[:, 0] += wave_l * wave_env * (0.023 + 0.004 * (t / dur))
    song.dry[:, 1] += wave_r * wave_env * (0.023 + 0.004 * (t / dur))
    return apply_reverb(song.dry, 0.23, seed=113, decay=3.2)


def main():
    write_track("fishing_bgm_lake.mp3", render_lake())
    write_track("fishing_bgm_creek.mp3", render_creek())
    write_track("fishing_bgm_coast.mp3", render_coast())


if __name__ == "__main__":
    main()
