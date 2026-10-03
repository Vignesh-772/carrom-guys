#!/usr/bin/env python3
"""Cut the game's sound effects out of CC0 recordings.

    tools/fetch_art.sh --sounds        # downloads the sources into build/art-src
    python3 tools/make_sounds.py [build/art-src]

Every source is CC0 (licence confirmed on its page; see
unity/Assets/Carrom/Art/CREDITS.md). Each one-shot is sliced at a measured
onset, high-passed (a phone speaker plays almost nothing below ~500 Hz, so
rumble there only eats headroom), given a short fade in and out, and
normalised to -1 dBFS. Output: 16-bit mono WAV, 44.1 kHz, in
unity/Assets/Carrom/Resources/Carrom/Audio/. SoundBank falls back to its
synthesised sounds for anything missing.

Needs numpy, scipy and soundfile (pip install numpy scipy soundfile).
"""
import os
import sys

import numpy as np
import soundfile as sf
from scipy.signal import butter, resample_poly, sosfilt

RATE = 44100
OUT = "unity/Assets/Carrom/Resources/Carrom/Audio"

# name: (source file, onset seconds, length seconds, high-pass Hz, gain dB after normalising)
CUTS = {
    # Wooden crokinole discs clashing (Freesound 701280, 5ro4): the closest
    # recording to two carrom coins meeting.
    "coin_hit_1": ("fs_701280.ogg", 0.513, 0.16, 300, 0),
    "coin_hit_2": ("fs_701280.ogg", 3.795, 0.14, 300, -2),
    # Wooden chess pieces dropped on a wooden board (755250, IENBA): a fuller knock.
    "coin_hit_3": ("fs_755250.ogg", 9.964, 0.14, 300, -1),
    "coin_hit_4": ("fs_755250.ogg", 14.528, 0.13, 300, -1),
    # Solid balls struck together (539854, Za-Games): the heavier striker's crack,
    # nearly all of it in the 1-2.5 kHz band a phone speaker plays.
    "striker_hit_1": ("fs_539854.ogg", 0.0, 0.2, 250, 0),
    "striker_hit_2": ("fs_755250.ogg", 12.196, 0.15, 250, 0),
    # A wooden piece tapped on a board (569788, taure): a coin meeting the frame.
    "cushion_1": ("fs_569788.ogg", 7.339, 0.13, 350, -2),
    "cushion_2": ("fs_569788.ogg", 6.262, 0.13, 350, -2),
    # A ball dropping into a pocket (441857, Yarmonics), with its boom taken out.
    "pocket": ("fs_441857.ogg", 0.0, 0.5, 550, 0),
    # Wooden UI confirmation (822568, qubodup) for button taps.
    "tap": ("fs_822568.ogg", 0.0, 0.2, 300, -4),
    # A short select blip (Kenney Interface Sounds) for "your turn".
    "turn": ("kenney_interface/Audio/select_001.ogg", 0.0, 0.08, 300, -6),
}


def load(path):
    x, sr = sf.read(path, always_2d=True)
    x = x.mean(axis=1)
    if sr != RATE:
        g = np.gcd(sr, RATE)
        x = resample_poly(x, RATE // g, sr // g)
    return x


def first_onset(x, threshold=0.2):
    env = np.abs(x)
    idx = np.argmax(env > threshold * env.max())
    return idx / RATE


def cut(src_dir, name, spec):
    src, at, length, hp, gain_db = spec
    x = load(os.path.join(src_dir, src))
    if at == 0.0:
        at = first_onset(x)
    start = max(0, int((at - 0.004) * RATE))
    seg = x[start:start + int(length * RATE)].copy()
    sos = butter(2, hp, btype="highpass", fs=RATE, output="sos")
    # Filter with some pre-roll so the filter's start-up transient is not in the cut.
    pre = x[max(0, start - 2048):start]
    seg = sosfilt(sos, np.concatenate([pre, seg]))[len(pre):]
    n = len(seg)
    fade_in = min(n, int(0.002 * RATE))
    seg[:fade_in] *= np.linspace(0, 1, fade_in)
    tail = min(n, int(0.04 * RATE))
    seg[-tail:] *= np.linspace(1, 0, tail) ** 2
    peak = np.abs(seg).max()
    if peak > 0:
        seg *= (10 ** (-1 / 20)) / peak * (10 ** (gain_db / 20))
    out = os.path.join(OUT, name + ".wav")
    sf.write(out, seg.astype(np.float32), RATE, subtype="PCM_16")
    spec_ = np.abs(np.fft.rfft(seg * np.hanning(n))) ** 2
    fr = np.fft.rfftfreq(n, 1 / RATE)
    centroid = (fr * spec_).sum() / spec_.sum()
    above = spec_[fr > 500].sum() / spec_.sum()
    print(f"{out}: {n / RATE * 1000:.0f} ms, centroid {centroid:.0f} Hz, {above:.0%} above 500 Hz")


def main():
    src_dir = sys.argv[1] if len(sys.argv) > 1 else "build/art-src"
    os.makedirs(OUT, exist_ok=True)
    for name, spec in CUTS.items():
        cut(src_dir, name, spec)


if __name__ == "__main__":
    main()
