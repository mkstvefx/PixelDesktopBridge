"""How loud a recording is, and how much of it is a tone of 1000 Hz, the video, and one of 400 Hz, the call. Argument: a raw file, 16 bit, one channel, 48000 Hz."""
import array
import math
import sys

RATE, PIECE, TONES = 48000, 4800, (1000, 400)

samples = array.array("h")
with open(sys.argv[1], "rb") as file:
    data = file.read()
samples.frombytes(data[: len(data) // 2 * 2])
if len(samples) < PIECE:
    sys.exit("nothing was recorded")

total = 0.0
tones = dict.fromkeys(TONES, 0.0)
pieces = len(samples) // PIECE
for number in range(pieces):  # Of 0.1 s each, so that a gap in the sound does not make the tone cancel itself out.
    piece = samples[number * PIECE : (number + 1) * PIECE]
    total += sum(x * x for x in piece) / PIECE
    for tone in TONES:
        turn = 2 * math.pi * tone / RATE
        real = sum(x * math.cos(turn * i) for i, x in enumerate(piece))
        imaginary = sum(x * math.sin(turn * i) for i, x in enumerate(piece))
        tones[tone] += 2 * (real * real + imaginary * imaginary) / PIECE**2

shares = ", ".join(f"{tone} Hz: {100 * power / total if total else 0:.0f} %" for tone, power in tones.items())
print(f"{len(samples) / RATE:.1f} s recorded, loudness {math.sqrt(total / pieces):.0f} of 32767, of which {shares}")
