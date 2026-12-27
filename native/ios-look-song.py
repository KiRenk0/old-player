"""Writes a made-up song with lyrics for the simulator run in .github/workflows/ios.yml: practice.wav and practice.lrc."""
import math, os, struct, sys, wave

LYRICS = """[roman:yes]
[00:05.00]<00:05.00>夜<00:05.26>色<00:05.52>慢<00:05.78>慢<00:06.04>落<00:06.30>在<00:06.56>窗<00:06.82>台<00:07.72>
Night comes slowly to the window
ye se man man luo zai chuang tai
[00:08.20]<00:08.20>We <00:08.48>keep <00:08.76>a <00:09.04>little <00:09.32>light <00:09.60>inside<00:11.40>
我们心里留着一点光
[00:12.60]v2:<00:12.60>你<00:12.83>的<00:13.06>声<00:13.29>音<00:13.52>像<00:13.75>远<00:13.98>处<00:14.21>的<00:14.44>海<00:15.84>
Your voice is like the distant sea
ni de sheng yin xiang yuan chu de hai
[00:16.30]<00:16.30>And <00:16.60>every <00:16.90>wave <00:17.20>is <00:17.50>calling <00:17.80>me <00:18.10>home<00:20.10>
[bg:<00:18.10>(calling <00:18.70>home)<00:19.90>]
每一道浪都在唤我回家
[00:26.00]<00:26.00>风<00:26.30>停<00:26.60>了 <00:26.90>歌<00:27.20>还<00:27.50>在<00:27.80>唱<00:29.30>
[00:30.20]a line without word times
"""
RATE, SECONDS = 44100, 35

folder = sys.argv[1]
os.makedirs(folder, exist_ok=True)
with open(os.path.join(folder, "practice.lrc"), "w", encoding="utf-8") as f:
    f.write(LYRICS)
data = bytearray()
for i in range(RATE * SECONDS):
    t = i / RATE
    # Every second another tone, so that a place in a recording can be told from what is heard there.
    tone = 220 * 2 ** ((int(t) * 7 % 24) / 12)
    v = 0.3 * math.sin(2 * math.pi * tone * t) * math.exp(-2 * (t % 1)) + 0.1 * math.sin(2 * math.pi * 110 * t)
    data += struct.pack("<hh", int(v * 32767), int(v * 32767))
with wave.open(os.path.join(folder, "practice.wav"), "wb") as w:
    w.setnchannels(2)
    w.setsampwidth(2)
    w.setframerate(RATE)
    w.writeframes(bytes(data))
