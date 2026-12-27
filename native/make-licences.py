"""Writes shared/licences.txt: what both players contain and the licence texts, collected from the toolchain folder.

Usage: python make-licences.py <toolchain folder>
"""
import glob, os, re, sys, tarfile, zipfile

tools = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))


def read(*path):
    found = glob.glob(os.path.join(tools, *path))
    if not found: sys.exit(f"missing {path}")
    return open(sorted(found)[-1], encoding='utf-8-sig', errors='ignore').read()


def from_jar(pattern, name):
    jars = sorted(glob.glob(os.path.join(tools, 'gradle-home/caches/modules-2/files-2.1', pattern)))
    if not jars: sys.exit(f"missing {pattern}")
    with zipfile.ZipFile(jars[-1]) as z: return z.read(name).decode('utf-8')


def utf8cpp():
    with tarfile.open(os.path.join(tools, 'download/taglib-2.1.1.tar.gz')) as archive:
        return archive.extractfile('taglib-2.1.1/3rdparty/utfcpp/LICENSE').read().decode('utf-8')


INTRO = """Old Player uses the open-source software listed here. The licence texts follow after the list.

The LGPL parts (FFmpeg, TagLib, TagLibSharp) are separate library files that you may replace with your own builds. Their source code is at the addresses given; See native/build-ffmpeg-android.sh and native/build-media-ios.sh for reproducible build instructions. The mobile builds include the following libraries in their replaceable FFmpeg libraries or OPMedia framework."""

# name and version, where, licence, holder, source
PARTS = [
    ("Spleeter, pretrained 2-stem model (weights rounded to 8 bits)", "Windows, Android, iOS", "MIT", "2019-present Deezer SA", "https://github.com/deezer/spleeter"),
    ("IPA dictionary (mecab-ipadic 2.7.0), shortened, for the readings of Japanese lyrics", "Windows, Android, iOS", "IPADIC licence", "2000-2003 Nara Institute of Science and Technology; Institute for New Generation Computer Technology", "https://github.com/taku910/mecab"),
    ("pinyin-data, phrase-pinyin-data", "Windows, Android, iOS", "MIT", "2016 mozillazg", "https://github.com/mozillazg/pinyin-data, https://github.com/mozillazg/phrase-pinyin-data"),
    ("Chinese Polyphones with Pinyin (g2pM), counted", "Windows, Android, iOS", "Apache 2.0", "Kakao Brain", "https://github.com/kakaobrain/g2pM"),
    ("OpenCC, table of simplified characters", "Windows, Android, iOS", "Apache 2.0", "Carbo Kuo and contributors", "https://github.com/BYVoid/OpenCC"),
    ("FFmpeg 8.1, LGPL shared build by BtbN", "Windows", "LGPL 3.0", "the FFmpeg developers", "https://ffmpeg.org, https://github.com/BtbN/FFmpeg-Builds\n(this build also contains the libraries named there, among them libopenmpt, game-music-emu, soxr and dav1d)"),
    ("FFmpeg 8.1.4, audio only", "Android, iOS", "LGPL 2.1 or later", "the FFmpeg developers", "https://ffmpeg.org/releases/ffmpeg-8.1.4.tar.xz"),
    ("libopenmpt 0.8.11", "Android, iOS", "BSD 3-Clause", "OpenMPT Project Developers and Contributors, Olivier Lapicque", "https://lib.openmpt.org"),
    ("minimp3, stb_vorbis (in libopenmpt)", "Android, iOS", "CC0 1.0 / public domain", "lieff, Sean Barrett", "https://github.com/lieff/minimp3, https://github.com/nothings/stb"),
    ("LAME 3.100", "Android, iOS", "LGPL 2.0 or later", "LAME project contributors", "https://lame.sourceforge.io/"),
    ("libogg 1.3.6, libvorbis 1.3.7, Opus 1.5.2", "Android, iOS", "BSD 3-Clause", "Xiph.Org Foundation and contributors", "https://downloads.xiph.org/releases/"),
    ("Chromaprint 1.6.0 with Kiss FFT", "Android, iOS", "LGPL 2.1, MIT and BSD 3-Clause", "Chromaprint developers and Mark Borgerding", "https://github.com/acoustid/chromaprint/releases/tag/v1.6.0"),
    ("TagLib 2.1.1 and UTF8-CPP", "iOS", "LGPL 2.1 and Boost 1.0", "Scott Wheeler, TagLib contributors and UTF8-CPP authors", "https://taglib.org/releases/taglib-2.1.1.tar.gz"),
    ("LLVM libc++", "Android", "Apache 2.0 with LLVM exceptions", "the LLVM contributors", "https://libcxx.llvm.org"),
    ("TagLib, with the Kotlin wrapper io.github.kyant0:taglib 1.0.6", "Android", "TagLib: LGPL 2.1 or MPL 1.1; wrapper: Apache 2.0", "Scott Wheeler and the TagLib contributors, Kyant", "https://taglib.org, https://github.com/Kyant0/taglib"),
    ("AndroidX with Jetpack Compose and Media3, Guava", "Android", "Apache 2.0", "The Android Open Source Project, Google", "https://github.com/androidx, https://github.com/google/guava"),
    ("Kotlin, kotlinx.coroutines", "Android", "Apache 2.0", "JetBrains and contributors", "https://github.com/JetBrains/kotlin, https://github.com/Kotlin/kotlinx.coroutines"),
    ("OkHttp 5.5.1, Okio", "Android", "Apache 2.0", "Square, Inc.", "https://github.com/square/okhttp, https://github.com/square/okio"),
    ("smbj 0.15.0, asn-one 0.6.0", "Android", "Apache 2.0", "the SMBJ contributors", "https://github.com/hierynomus/smbj, https://github.com/hierynomus/asn-one"),
    ("Bouncy Castle", "Android", "Bouncy Castle Licence (MIT)", "The Legion of the Bouncy Castle Inc.", "https://www.bouncycastle.org"),
    ("MBassador 1.3.2", "Android", "MIT", "Benjamin Diedrichsen", "https://github.com/bennidi/mbassador"),
    ("QuickJS, with the Kotlin wrapper io.github.dokar3:quickjs-kt 1.1.4 and c-vector", "Android", "QuickJS and c-vector: MIT; wrapper: Apache 2.0", "Fabrice Bellard, Charlie Gordon; Evan Teran; Dokar", "https://bellard.org/quickjs, https://github.com/eteran/c-vector, https://github.com/dokar3/quickjs-kt"),
    ("SLF4J", "Android", "MIT", "QOS.ch", "https://www.slf4j.org"),
    (".NET 10 with WPF, Microsoft.Data.Sqlite", "Windows", "MIT", ".NET Foundation and Contributors, Microsoft Corporation", "https://github.com/dotnet"),
    ("CommunityToolkit.Mvvm 8.4.0", "Windows", "MIT", ".NET Foundation and Contributors", "https://github.com/CommunityToolkit/dotnet"),
    ("FFmpeg.AutoGen 8.1.0", "Windows", "MIT", "Ruslan Balanukhin (Rationale One)", "https://github.com/Ruslan-B/FFmpeg.AutoGen"),
    ("NAudio 2.2.1", "Windows", "MIT", "Mark Heath", "https://github.com/naudio/NAudio"),
    ("OpenTK 4.9.4, GLWpfControl 4.3.6", "Windows", "MIT", "Stefanos Apostolopoulos, Team OpenTK", "https://github.com/opentk"),
    ("GLFW 3.4", "Windows", "zlib/libpng", "Marcus Geelnard, Camilla Löwy", "https://www.glfw.org"),
    ("SQLitePCLRaw 3.0.5", "Windows", "Apache 2.0", "SourceGear, LLC", "https://github.com/ericsink/SQLitePCL.raw"),
    ("SQLite", "Windows", "public domain", "D. Richard Hipp and others", "https://sqlite.org"),
    ("Jint 4.18.2", "Windows", "BSD 2-Clause", "2013 Sebastien Ros", "https://github.com/sebastienros/jint"),
    ("Acornima 1.9.1", "Windows", "BSD 3-Clause", "Adam Simon", "https://github.com/adams85/acornima"),
    ("TagLibSharp 2.3.0", "Windows", "LGPL 2.1", "Brian Nickel and other contributors", "https://github.com/mono/taglib-sharp"),
]

MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""

BSD_START = """Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution."""

BSD_END = """THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE."""

LLVM = """As an exception, if, as a result of your compiling your source code, portions of this Software are embedded into an Object form of such source code, you may redistribute such embedded portions in such Object form without complying with the conditions of Sections 4(a), 4(b) and 4(d) of the License."""

TEXTS = [
    ("MIT License (for the parts marked MIT, with the copyright holders named in the list)", MIT),
    ("libogg", read('codecs/libogg-1.3.6/COPYING')),
    ("libvorbis", read('codecs/libvorbis-1.3.7/COPYING')),
    ("Opus", read('codecs/opus-1.5.2/COPYING')),
    ("LAME", read('codecs/lame-3.100/COPYING')),
    ("Chromaprint", read('codecs/chromaprint-1.6.0/LICENSE.md').replace('License\n=======', 'License', 1)),
    ("Kiss FFT", read('codecs/chromaprint-1.6.0/src/3rdparty/kissfft/COPYING') + read('codecs/chromaprint-1.6.0/src/3rdparty/kissfft/LICENSES/BSD-3-Clause')),
    ("UTF8-CPP", utf8cpp()),
    ("IPA dictionary", read('readings/src/mecab/mecab-ipadic/COPYING')),
    ("libopenmpt: BSD 3-Clause", read('openmpt/src/LICENSE')),
    ("Jint: BSD 2-Clause", f"Copyright (c) 2013, Sebastien Ros. All rights reserved.\n\n{BSD_START}\n\n{BSD_END}"),
    ("Acornima: BSD 3-Clause", f"Copyright (c) Adam Simon. All rights reserved.\n\n{BSD_START}\n\n3. Neither the name of Acornima nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.\n\n{BSD_END}"),
    ("GLFW: zlib/libpng", read('nuget/opentk.redist.glfw/3.4.0.44/COPYING.md')),
    ("Bouncy Castle", from_jar('org.bouncycastle/bcprov-jdk18on/*/*/*.jar', 'META-INF/LICENSE.md')),
    ("Apache License 2.0", from_jar('com.google.guava/guava/33.4.0-jre/*/*.jar', 'META-INF/LICENSE')),
    ("LLVM exception to the Apache License 2.0", LLVM),
    ("GNU Lesser General Public License 2.1", read('ffmpeg-8.1.4/COPYING.LGPLv2.1')),
    ("GNU Lesser General Public License 3.0", read('ffmpeg-8.1.4/COPYING.LGPLv3')),
    ("GNU General Public License 3.0 (the LGPL 3.0 is an addition to it; no part here is under the GPL alone)", read('ffmpeg-8.1.4/COPYING.GPLv3')),
]


def flow(text):
    """Joins the hard-wrapped lines of a paragraph, so that the text fits any window; lists and headings keep their lines."""
    out = []
    for p in re.split(r'\n\s*\n', text.replace('\r', '').replace('\f', '\n').strip('\n')):
        lines = [l.strip() for l in p.split('\n')]
        if len(lines) > 1 and max(map(len, lines)) > 55 and not re.search(r'^(\*|copyright)', '\n'.join(lines[1:]), re.I | re.M): lines = [' '.join(lines)]
        out.append('\n'.join(lines))
    return '\n\n'.join(out)


text = INTRO + '\n\n' + '\n\n'.join(f"{n}  [{w}]\n{l} · © {h}\n{s}" for n, w, l, h, s in PARTS)
for title, body in TEXTS: text += f"\n\n\n======== {title} ========\n\n{flow(body)}"
out = os.path.join(here, '..', 'shared', 'licences.txt')
open(out, 'w', encoding='utf-8', newline='\n').write(re.sub(r'\n{3,}', '\n\n', text) + '\n')
print(os.path.getsize(out), 'bytes', text.count('\n\n'), 'paragraphs')
