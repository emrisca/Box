"""Makes assets/done.wav, the agent's "done" chime: two soft sine notes falling from E to C over a low C.
Modelled on Hermes Desktop's default completion sound, "Two-note comfort" (MIT, Nous Research)."""
import math, os, struct, wave

RATE = 44100
NOTES = [  # start, length, attack, level, frequency
    (0.00, 0.22, 0.03, 0.05, 329.63),
    (0.08, 0.52, 0.08, 0.07, 261.63),
    (0.08, 0.46, 0.10, 0.02, 130.81),
]
PEAK = 0.16   # of full scale: quiet on purpose

samples = [0.0] * int(RATE * 0.65)
for start, length, attack, level, freq in NOTES:
    for i in range(int(length * RATE)):
        t = i / RATE
        # exponential rise and fall from near silence, as Web Audio does it
        if t < attack:
            gain = 1e-4 * (level / 1e-4) ** (t / attack)
        else:
            gain = level * (1e-4 / level) ** ((t - attack) / (length - attack))
        samples[int(start * RATE) + i] += gain * math.sin(2 * math.pi * freq * t)

scale = PEAK / max(abs(s) for s in samples)
path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "done.wav")
with wave.open(path, "wb") as out:
    out.setnchannels(1)
    out.setsampwidth(2)
    out.setframerate(RATE)
    out.writeframes(b"".join(struct.pack("<h", int(s * scale * 32767)) for s in samples))
