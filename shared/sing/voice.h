// The voice taken out of the music, for Android (voice.cpp) and iOS (CVoice). VoiceNet.cs and VoiceSeparator.cs in
// windows/OldPlayer.Core/Audio are the same in C#; the
// comments are there. No system in here, so that native/voice-check.cpp can hold it against shared/testdata/voice.json on a PC.
#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <stdexcept>
#include <thread>
#include <vector>

namespace voice {
constexpr int Frames = 64, Bins = 1024, Size = 2 * Frames * Bins;
constexpr int Rows = 6, Columns = 16, Depth = 256, K = 5;
constexpr int DownSize[] = {2, 16, 32, 64, 128, 256, 512};
constexpr int UpIn[] = {512, 512, 256, 128, 64, 32}, UpOut[] = {256, 128, 64, 32, 16, 1};
using Floats = std::vector<float>;
typedef float V __attribute__((vector_size(16), aligned(4)));

template <int N> inline void strip(const float* a, const float* b, float* c, int depth) {
    V s[N][4];
    for (int r = 0; r < N; r++) for (int j = 0; j < 4; j++) s[r][j] = *(const V*)(c + r * Columns + 4 * j);
    for (; depth > 0; depth--, a += Rows, b += Columns) {
        const V x0 = *(const V*)b, x1 = *(const V*)(b + 4), x2 = *(const V*)(b + 8), x3 = *(const V*)(b + 12);
        for (int r = 0; r < N; r++) {
            const float w = a[r];
            s[r][0] += x0 * w; s[r][1] += x1 * w; s[r][2] += x2 * w; s[r][3] += x3 * w;
        }
    }
    for (int r = 0; r < N; r++) for (int j = 0; j < 4; j++) *(V*)(c + r * Columns + 4 * j) = s[r][j];
}

inline void multiply(const float* a, const float* b, float* c, int strips, int depth) {
    std::fill_n(c, strips * Rows * Columns, 0.f);
    for (int from = 0; from < depth; from += Depth)
        for (int s = 0; s < strips; s++) {
            const float *pa = a + ((size_t)s * depth + from) * Rows, *pb = b + from * Columns;
            float* pc = c + s * Rows * Columns;
            const int n = std::min(Depth, depth - from);
#ifdef __aarch64__
            strip<6>(pa, pb, pc, n); // 32 registers hold all of it
#else
            for (int r = 0; r < Rows; r += 2) strip<2>(pa + r, pb, pc + r * Columns, n);
#endif
        }
}

struct Layer { int in, out; Floats strips, bias, factor, offset; };

class Net {
    Layer down[6], up[6];
    Floats last, lastBias, downOut[6], upOut[6], next, columns, room;

    static Floats floats(const uint8_t*& at, const uint8_t* end, size_t count) {
        if ((size_t)(end - at) < count * 4) throw std::runtime_error("voice.bin");
        Floats a(count);
        memcpy(a.data(), at, count * 4);
        at += count * 4;
        return a;
    }

    static Layer layer(const uint8_t*& at, const uint8_t* end, int in, int out, bool isUp, bool norm) {
        Layer l{in, out, {}, {}, {}, {}};
        const Floats scale = floats(at, end, out);
        const size_t n = (size_t)in * out * K * K;
        if ((size_t)(end - at) < n) throw std::runtime_error("voice.bin");
        const auto* q = (const int8_t*)at;
        at += n;
        l.bias = floats(at, end, out);
        if (norm) { l.factor = floats(at, end, out); l.offset = floats(at, end, out); }
        const int depth = isUp ? in : in * K * K, rows = isUp ? out * K * K : out;
        l.strips.assign((size_t)(rows + Rows - 1) / Rows * Rows * depth, 0.f);
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < depth; k++)
                l.strips[(size_t)(r / Rows) * Rows * depth + k * Rows + r % Rows] = isUp ? q[(size_t)k * rows + r] * scale[r / (K * K)] : q[(size_t)r * depth + k] * scale[r];
        return l;
    }

    void goDown(const Layer& l, const float* x, float* y, int h, int w) {
        const int ho = h / 2, wo = w / 2, depth = l.in * K * K, strips = (l.out + Rows - 1) / Rows;
        float *b = room.data(), *c = b + (size_t)depth * Columns;
        for (int row = 0; row < ho; row++)
            for (int left = 0; left < wo; left += Columns) {
                float* to = b;
                for (int ch = 0; ch < l.in; ch++)
                    for (int ky = 0; ky < K; ky++) {
                        const int yi = 2 * row + ky - 1;
                        if (yi < 0 || yi >= h) { std::fill_n(to, K * Columns, 0.f); to += K * Columns; continue; }
                        const float* line = x + (size_t)(ch * h + yi) * w;
                        for (int kx = 0; kx < K; kx++, to += Columns) {
                            int xi = 2 * left + kx - 1;
                            for (int j = 0; j < Columns; j++, xi += 2) to[j] = (unsigned)xi < (unsigned)w ? line[xi] : 0.f;
                        }
                    }
                multiply(l.strips.data(), b, c, strips, depth);
                for (int o = 0; o < l.out; o++) {
                    float* into = y + (size_t)(o * ho + row) * wo + left;
                    for (int j = 0; j < Columns; j++) into[j] = c[o * Columns + j] + l.bias[o];
                }
            }
    }

    void goUp(const Layer& l, const float* x, float* y, int h, int w) {
        const int size = h * w, blocks = size / Columns, wo = 2 * w, ho = 2 * h;
        float *b = columns.data(), *c = room.data();
        for (int block = 0; block < blocks; block++)
            for (int ch = 0; ch < l.in; ch++) memcpy(b + (size_t)(block * l.in + ch) * Columns, x + (size_t)ch * size + block * Columns, Columns * 4);
        std::fill_n(y, (size_t)l.out * ho * wo, 0.f);
        for (int firstOut = 0; firstOut < l.out; firstOut += Rows) {
            const int outs = std::min(Rows, l.out - firstOut), strips = (outs * K * K + Rows - 1) / Rows;
            for (int block = 0; block < blocks; block++) {
                multiply(l.strips.data() + (size_t)firstOut * K * K * l.in, b + (size_t)block * l.in * Columns, c, strips, l.in);
                const int row = block / (w / Columns), left = block % (w / Columns) * Columns;
                for (int o = 0; o < outs; o++)
                    for (int ky = 0; ky < K; ky++) {
                        const int yo = 2 * row + ky - 1;
                        if (yo < 0 || yo >= ho) continue;
                        float* line = y + (size_t)((firstOut + o) * ho + yo) * wo;
                        for (int kx = 0; kx < K; kx++) {
                            const float* from = c + ((o * K + ky) * K + kx) * Columns;
                            int xo = 2 * left + kx - 1;
                            for (int j = 0; j < Columns; j++, xo += 2) if ((unsigned)xo < (unsigned)wo) line[xo] += from[j];
                        }
                    }
            }
        }
        for (int o = 0; o < l.out; o++) {
            float* into = y + (size_t)o * ho * wo;
            for (int n = 0; n < ho * wo; n++) into[n] = std::max(0.f, into[n] + l.bias[o]) * l.factor[o] + l.offset[o];
        }
    }

public:
    Net(const uint8_t*& at, const uint8_t* end) {
        for (int i = 0; i < 6; i++) down[i] = layer(at, end, DownSize[i], DownSize[i + 1], false, i < 5);
        for (int i = 0; i < 6; i++) up[i] = layer(at, end, UpIn[i], UpOut[i], true, true);
        last = floats(at, end, 2 * 16);
        lastBias = floats(at, end, 2);
        for (int i = 0; i < 6; i++) {
            downOut[i].resize((size_t)DownSize[i + 1] * (Frames >> (i + 1)) * (Bins >> (i + 1)));
            upOut[i].resize((size_t)(i < 5 ? UpIn[i + 1] : 1) * (Frames >> (5 - i)) * (Bins >> (5 - i)));
        }
        next.resize((size_t)16 * Frames * Bins / 4);
        columns.resize((size_t)32 * Frames * Bins / 4);
        room.resize((size_t)(256 * K * K + 516) * Columns);
    }

    void run(const float* x, float* output) {
        for (int i = 0; i < 6; i++) {
            const int h = Frames >> i, w = Bins >> i, size = h * w / 4;
            const Layer& l = down[i];
            goDown(l, x, downOut[i].data(), h, w);
            if (i == 5) break;
            for (int o = 0; o < l.out; o++) {
                const float f = l.factor[o], add = l.offset[o], *from = downOut[i].data() + (size_t)o * size;
                float* to = next.data() + (size_t)o * size;
                for (int n = 0; n < size; n++) { const float v = from[n] * f + add; to[n] = v < 0 ? v * .2f : v; }
            }
            x = next.data();
        }
        for (int i = 0; i < 6; i++) {
            size_t skip = 0;
            if (i < 5) { skip = downOut[4 - i].size(); std::copy(downOut[4 - i].begin(), downOut[4 - i].end(), upOut[i].begin()); }
            goUp(up[i], i == 0 ? downOut[5].data() : upOut[i - 1].data(), upOut[i].data() + skip, Frames >> (6 - i), Bins >> (6 - i));
        }
        for (int o = 0; o < 2; o++)
            for (int t = 0; t < Frames; t++) {
                float* y = output + (size_t)(o * Frames + t) * Bins;
                std::fill_n(y, Bins, lastBias[o]);
                for (int ky = 0; ky < 4; ky++) {
                    const int ty = t + 2 * ky - 3;
                    if (ty < 0 || ty >= Frames) continue;
                    for (int kx = 0; kx < 4; kx++) {
                        const int shift = 2 * kx - 3, begin = std::max(0, -shift), end = std::min(Bins, Bins - shift);
                        const float weight = last[(o * 4 + ky) * 4 + kx], *from = upOut[5].data() + ty * Bins;
                        for (int f = begin; f < end; f++) y[f] += from[f + shift] * weight;
                    }
                }
                for (int f = 0; f < Bins; f++) y[f] = 1 / (1 + std::exp(-y[f]));
            }
    }
};

class VoiceNet {
    std::vector<Net> nets;
    Floats first = Floats(Size);
public:
    VoiceNet(const uint8_t* data, size_t size) {
        const uint8_t *at = data + 4, *end = data + size;
        if (size < 4 || memcmp(data, "OPV1", 4) != 0) throw std::runtime_error("voice.bin");
        nets.reserve(2);
        nets.emplace_back(at, end);
        nets.emplace_back(at, end);
        if (at != end) throw std::runtime_error("voice.bin");
    }
    /** The two halves run side by side. */
    void run(const float* mags, float* mask) {
        std::thread other([&] { nets[0].run(mags, first.data()); });
        nets[1].run(mags, mask);
        other.join();
        for (int i = 0; i < Size; i++) {
            const float v = first[i] * first[i], a = mask[i] * mask[i];
            mask[i] = v / (v + a + 1e-10f);
        }
    }
};

class Separator {
    static constexpr double GridHz = 44100.0 / 4096;
    VoiceNet net;
    int fft = 4096, half;
    Floats win, cosine, sine, re, im, mags = Floats(Size), mask = Floats(Size), readPart = Floats(Bins), writePart, tail;
    std::vector<int> reversed, readAt = std::vector<int>(Bins), writeAt;

    void transform(float* r, float* i) const {
        for (int size = 1, step = half; size < fft; size *= 2, step /= 2)
            for (int start = 0; start < fft; start += 2 * size) {
                float *__restrict ar = r + start, *__restrict ai = i + start, *__restrict br = ar + size, *__restrict bi = ai + size;
                for (int n = 0, t = 0; n < size; n++, t += step) {
                    const float c = cosine[t], s = sine[t], x = br[n] * c - bi[n] * s, y = br[n] * s + bi[n] * c;
                    br[n] = ar[n] - x; bi[n] = ai[n] - y; ar[n] += x; ai[n] += y;
                }
            }
    }
    void size(const float* r, const float* i, int k, float& left, float& right) const {
        const int o = (fft - k) & (fft - 1);
        const float a = r[k] + r[o], b = i[k] - i[o], c = i[k] + i[o], d = r[o] - r[k];
        left = std::sqrt(a * a + b * b) * .5f;
        right = std::sqrt(c * c + d * d) * .5f;
    }

public:
    const int hop, window;
    Separator(const uint8_t* data, size_t bytes, int rate) : net(data, bytes), hop(std::max(64, (int)std::lround(1024.0 * rate / 44100))), window(4 * hop) {
        while (fft < window) fft *= 2;
        half = fft / 2;
        win.resize(window);
        for (int i = 0; i < window; i++) win[i] = (float)(0.5 - 0.5 * std::cos(2 * M_PI * i / window));
        cosine.resize(half); sine.resize(half); reversed.resize(fft);
        for (int i = 0; i < half; i++) { cosine[i] = (float)std::cos(2 * M_PI * i / fft); sine[i] = (float)std::sin(-2 * M_PI * i / fft); }
        for (int i = 1; i < fft; i++) reversed[i] = reversed[i >> 1] >> 1 | ((i & 1) ? half : 0);
        re.resize((size_t)Frames * fft); im.resize((size_t)Frames * fft); tail.resize(window * 2);
        for (int k = 0; k < Bins; k++) {
            const double at = k * GridHz * fft / rate;
            readAt[k] = at < half ? (int)at : -1;
            readPart[k] = (float)(at - std::floor(at));
        }
        writeAt.resize(half + 1); writePart.resize(half + 1);
        for (int k = 0; k <= half; k++) {
            const double at = (double)k * rate / fft / GridHz;
            writeAt[k] = at < Bins - 1 ? (int)at : -1;
            writePart[k] = (float)(at - std::floor(at));
        }
    }
    int span() const { return (Frames - 1) * hop + window; }
    void reset() { std::fill(tail.begin(), tail.end(), 0.f); }

    /** [mix]: span() interleaved stereo frames; [voice]: room for count * hop. */
    void run(const float* mix, int first, int count, float* voice) {
        const float scale = 4096.f / window;
        for (int f = 0; f < Frames; f++) {
            float *r = re.data() + (size_t)f * fft, *i = im.data() + (size_t)f * fft;
            std::fill_n(r, fft, 0.f);
            std::fill_n(i, fft, 0.f);
            const float* from = mix + (size_t)f * hop * 2;
            for (int n = 0; n < window; n++) { r[reversed[n]] = from[2 * n] * win[n]; i[reversed[n]] = from[2 * n + 1] * win[n]; }
            transform(r, i);
            float *left = mags.data() + f * Bins, *right = mags.data() + (Frames + f) * Bins;
            for (int k = 0; k < Bins; k++) {
                if (readAt[k] < 0) { left[k] = right[k] = 0; continue; }
                float l0, r0, l1, r1;
                size(r, i, readAt[k], l0, r0);
                size(r, i, readAt[k] + 1, l1, r1);
                left[k] = (l0 + (l1 - l0) * readPart[k]) * scale;
                right[k] = (r0 + (r1 - r0) * readPart[k]) * scale;
            }
        }
        net.run(mags.data(), mask.data());
        for (int n = 0; n < count; n++) {
            const int f = first + n;
            float *r = re.data() + (size_t)f * fft, *i = im.data() + (size_t)f * fft;
            const float *left = mask.data() + f * Bins, *right = mask.data() + (Frames + f) * Bins;
            float topL = 0, topR = 0;
            for (int k = Bins - 64; k < Bins; k++) { topL += left[k] / 64; topR += right[k] / 64; }
            for (int k = 0; k <= half; k++) {
                const int at = writeAt[k], o = (fft - k) & (fft - 1);
                const float ml = at < 0 ? topL : left[at] + (left[at + 1] - left[at]) * writePart[k], mr = at < 0 ? topR : right[at] + (right[at + 1] - right[at]) * writePart[k];
                const float sr = (r[k] + r[o]) * .5f * ml, si = (i[k] - i[o]) * .5f * ml, dr = (r[k] - r[o]) * .5f * mr, di = (i[k] + i[o]) * .5f * mr;
                r[k] = sr + dr; i[k] = si + di; r[o] = sr - dr; i[o] = di - si;
            }
            for (int k = 0; k < fft; k++) if (const int j = reversed[k]; j > k) { std::swap(r[k], r[j]); std::swap(i[k], i[j]); }
            transform(i, r);
            for (int k = 0; k < window; k++) {
                const float w = win[k] / (1.5f * fft);
                tail[2 * k] += r[k] * w;
                tail[2 * k + 1] += i[k] * w;
            }
            memcpy(voice + (size_t)n * hop * 2, tail.data(), hop * 8);
            memmove(tail.data(), tail.data() + hop * 2, (size_t)(window - hop) * 8);
            std::fill(tail.end() - hop * 2, tail.end(), 0.f);
        }
    }
};
}
