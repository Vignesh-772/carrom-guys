#!/usr/bin/env python3
"""Prepare a Poly Haven HDRI for use as the table's reflection cubemap.

The wooden_lounge HDRI has ceiling downlights some 10 000x brighter than the
room. Mirrored in a lacquered coin those become single-pixel sparkles that
bloom and flicker as the coin moves, so the luminance is clamped (hue kept)
before Unity convolves the cubemap. Everything else is left as photographed.

    python3 tools/make_hdri.py in.hdr out.hdr [max_luminance]

Pure Python + numpy: reads run-length-encoded Radiance files, writes flat ones.
"""
import sys

import numpy as np


def read_hdr(path):
    data = open(path, "rb").read()
    i = 0
    while True:  # header ends at an empty line
        j = data.index(b"\n", i)
        line, i = data[i:j], j + 1
        if line == b"":
            break
    j = data.index(b"\n", i)
    res, i = data[i:j].split(), j + 1
    height, width = int(res[1]), int(res[3])
    rgbe = np.zeros((height, width, 4), np.uint8)
    p = i
    for y in range(height):
        if not (data[p] == 2 and data[p + 1] == 2):
            raise ValueError("only new-style RLE scanlines are supported")
        p += 4
        for c in range(4):
            x = 0
            while x < width:
                n = data[p]
                p += 1
                if n > 128:
                    n -= 128
                    rgbe[y, x:x + n, c] = data[p]
                    p += 1
                else:
                    rgbe[y, x:x + n, c] = np.frombuffer(data[p:p + n], np.uint8)
                    p += n
                x += n
    e = rgbe[..., 3].astype(np.int32)
    scale = np.where(e > 0, np.ldexp(1.0, e - 136), 0.0)
    return rgbe[..., :3].astype(np.float64) * scale[..., None]


def write_hdr(path, img):
    height, width, _ = img.shape
    peak = img.max(axis=2)
    mant, expo = np.frexp(peak)
    scale = np.where(peak > 1e-32, mant * 256.0 / np.maximum(peak, 1e-32), 0.0)
    rgbe = np.zeros((height, width, 4), np.uint8)
    rgbe[..., :3] = np.clip(img * scale[..., None], 0, 255).astype(np.uint8)
    rgbe[..., 3] = np.where(peak > 1e-32, expo + 128, 0).astype(np.uint8)
    # New-style RLE scanlines with literal runs only. Flat scanlines are legal
    # but a dark pixel of (2, 2, x<128) at the start of a row reads as an RLE
    # marker in most decoders, so they are not safe to write.
    out = bytearray()
    for y in range(height):
        out += bytes((2, 2, width >> 8, width & 255))
        for c in range(4):
            row = rgbe[y, :, c].tobytes()
            for x in range(0, width, 128):
                chunk = row[x:x + 128]
                out.append(len(chunk))
                out += chunk
    with open(path, "wb") as f:
        f.write(b"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n")
        f.write(f"-Y {height} +X {width}\n".encode())
        f.write(bytes(out))


def main():
    src, dst = sys.argv[1], sys.argv[2]
    limit = float(sys.argv[3]) if len(sys.argv) > 3 else 24.0
    img = read_hdr(src)
    lum = img @ np.array([0.2126, 0.7152, 0.0722])
    k = np.minimum(1.0, limit / np.maximum(lum, 1e-9))
    out = img * k[..., None]
    write_hdr(dst, out)
    print(f"{dst}: {img.shape[1]}x{img.shape[0]}, peak luminance {lum.max():.0f} -> {min(lum.max(), limit):.0f}")


if __name__ == "__main__":
    main()
