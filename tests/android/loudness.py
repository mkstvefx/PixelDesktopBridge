"""How loud a recording is, and how much of it is a tone of 1000 Hz. Argument: a raw file, 16 bit, one channel, 48000 Hz."""
import array
import math
import sys

RATE, PIECE = 48000, 4800

samples = array.array("h")
with open(sys.argv[1], "rb") as file:
    data = file.read()
samples.frombytes(data[: len(data) // 2 * 2])
if len(samples) < PIECE:
    sys.exit("nothing was recorded")

total = tone = 0.0
turn = 2 * math.pi * 1000 / RATE
pieces = len(samples) // PIECE
for number in range(pieces):  # Of 0.1 s each, so that a gap in the sound does not make the tone cancel itself out.
    piece = samples[number * PIECE : (number + 1) * PIECE]
    total += sum(x * x for x in piece) / PIECE
    real = sum(x * math.cos(turn * i) for i, x in enumerate(piece))
    imaginary = sum(x * math.sin(turn * i) for i, x in enumerate(piece))
    tone += 2 * (real * real + imaginary * imaginary) / PIECE**2

share = 100 * tone / total if total else 0
print(f"{len(samples) / RATE:.1f} s recorded, loudness {math.sqrt(total / pieces):.0f} of 32767, of which 1000 Hz: {share:.0f} %")
