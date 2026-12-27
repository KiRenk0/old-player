// Joins two songs by beat, key and voice. A port of windows/OldPlayer.Core/Audio/SmartMix.cs for Android (mix.cpp) and iOS
// (CVoice); the comments there explain the why. Both must come to the decisions in shared/testdata/mix.json: native/mix-check.cpp.
#pragma once
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <functional>
#include <limits>
#include <optional>
#include <stdexcept>
#include <vector>

namespace mix {
using Floats = std::vector<float>;
constexpr double Pi = 3.14159265358979323846;

/// Where the item that is heard stands when frame `at` of a transition sounds.
struct Place { int at; bool second; int64_t itemFrame; };

/// Play the first song up to frame `cut`, then `samples` (stereo), then the second song from frame `resume` on.
struct Transition {
    int64_t cut = 0, resume = 0;
    Floats samples;
    std::vector<Place> places;
    bool onBeat = false;
    int beats = 0;
    double firstBpm = 0, secondBpm = 0, clash = 0;
};

struct Cancelled : std::runtime_error { Cancelled() : std::runtime_error("cancelled") {} };

/// Takes the voice out of a stereo piece; empty when that does not work.
using Voices = std::function<Floats(const float* stereo, int frames)>;

constexpr double TailSeconds = 45, HeadSeconds = 45;

namespace detail {
constexpr double LongestSeconds = 20, MostDropped = 16, MostStretch = 0.085, Step = 0.01;

inline double smooth(double x) { x = std::clamp(x, 0.0, 1.0); return x * x * (3 - 2 * x); }

/// In place, a power of two long.
class Transform {
    const int n;
    std::vector<float> cosines, sines;
public:
    explicit Transform(int size) : n(size), cosines(size / 2), sines(size / 2) {
        for (int k = 0; k < n / 2; k++) { cosines[k] = (float)std::cos(-2 * Pi * k / n); sines[k] = (float)std::sin(-2 * Pi * k / n); }
    }
    void run(float* re, float* im) const {
        for (int i = 1, j = 0; i < n; i++) {
            int bit = n >> 1;
            for (; j & bit; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { std::swap(re[i], re[j]); std::swap(im[i], im[j]); }
        }
        for (int size = 2; size <= n; size *= 2)
            for (int k = 0, turn = n / size; k < size / 2; k++) {
                const float c = cosines[k * turn], s = sines[k * turn];
                for (int i = k; i < n; i += size) {
                    const int j = i + size / 2;
                    const float x = re[j] * c - im[j] * s, y = re[j] * s + im[j] * c;
                    re[j] = re[i] - x; im[j] = im[i] - y; re[i] += x; im[i] += y;
                }
            }
    }
};

/// One of the two songs with everything known about it. Times are seconds from the start of its piece.
class Side {
    static constexpr int Bands = 24, ChromaSteps = 10;
    Floats onset, bass;
    std::vector<std::vector<float>> chroma;
    double usual = 0;
    const bool isEnd;

    void envelope(const float* stereo, int frames, Floats& out) const {
        for (size_t i = 0; i < out.size(); i++) {
            const int from = std::max(0, (int)(((double)i - 1) * Step * rate)), to = std::min(frames, (int)((i + 2) * Step * rate));
            double sum = 0;
            for (int k = 2 * from; k < 2 * to; k++) sum += stereo[k] * stereo[k];
            out[i] = (float)std::sqrt(sum / std::max(1, 2 * (to - from)));
        }
    }

    void spectrum(int steps) {
        constexpr int size = 2048;
        const int skip = std::max(1, (int)std::nearbyint(rate / 22050.0));
        const double low = rate / (double)skip;
        const int count = frames / skip;
        Floats mono(count), window(size), all(steps);
        for (int i = 0; i < count; i++) {
            float sum = 0;
            for (int k = 0; k < skip; k++) sum += samples[2 * (i * skip + k)] + samples[2 * (i * skip + k) + 1];
            mono[i] = sum / (2 * skip);
        }
        for (int i = 0; i < size; i++) window[i] = (float)(0.5 - 0.5 * std::cos(2 * Pi * i / size));
        std::vector<int> band(size / 2), note(size / 2);
        for (int k = 0; k < size / 2; k++) {
            const double hz = k * low / size;
            band[k] = hz < 30 ? -1 : std::min(Bands - 1, (int)(std::log2(hz / 30) * Bands / std::log2(low / 2 / 30)));
            note[k] = hz > 110 && hz < 2000 ? ((int)std::nearbyint(12 * std::log2(hz / 440)) % 12 + 12) % 12 : -1;
        }
        bass.assign(steps, 0);
        chroma.assign(steps / ChromaSteps + 1, std::vector<float>(12));
        const Transform transform(size);
        Floats re(size), im(size), now(Bands), before(Bands);
        for (int i = 0; i < steps; i++) {
            const int from = (int)(i * Step * low) - size / 2;
            for (int k = 0; k < size; k++) { re[k] = from + k >= 0 && from + k < count ? mono[from + k] * window[k] : 0; im[k] = 0; }
            transform.run(re.data(), im.data());
            std::fill(now.begin(), now.end(), 0.f);
            auto& notes = chroma[i / ChromaSteps];
            for (int k = 1; k < size / 2; k++) {
                const float power = re[k] * re[k] + im[k] * im[k];
                if (band[k] >= 0) now[band[k]] += power;
                if (note[k] >= 0) notes[note[k]] += std::sqrt(power);
            }
            float sum = 0, deep = 0;
            for (int b = 0; b < Bands; b++) {
                now[b] = std::log(1 + 100 * now[b] / size);
                const float rise = std::max(0.f, now[b] - before[b]);
                sum += rise;
                if (b < 5) deep += rise;
            }
            std::swap(now, before);
            if (i > 0) { all[i] = sum; bass[i] = deep; }
        }
        // Only what stands out from its surroundings is a beat.
        onset.assign(steps, 0);
        double around = 0;
        constexpr int reach = 40;
        for (int i = -reach; i < steps; i++) {
            if (i + reach < steps) around += all[i + reach];
            if (i - reach - 1 >= 0) around -= all[i - reach - 1];
            if (i >= 0) onset[i] = (float)std::max(0.0, all[i] - around / (std::min(steps - 1, i + reach) - std::max(0, i - reach) + 1));
        }
    }

    void findBeats() {
        const double span = std::min(24.0, end - begin);
        if (span < 6) return;
        const int from = (int)((isEnd ? end - span : begin) / Step);
        const int count = std::min((int)(span / Step), (int)onset.size() - from);
        const Floats part(onset.begin() + from, onset.begin() + from + count);
        double mean = 0, square = 0;
        for (const float v : part) { mean += v; square += v * v; }
        mean /= count;
        if (square <= 0 || mean <= 0) return;

        auto same = [&](double lag) {
            double sum = 0;
            const int whole = (int)lag;
            const double rest = lag - whole;
            for (int i = 0; i + whole + 1 < count; i++) sum += part[i] * (part[i + whole] * (1 - rest) + part[i + whole + 1] * rest);
            return sum / (count - whole);
        };
        double best = 0, wide = 0;
        for (double bpm = 62; bpm < 190; bpm *= 1.004) {
            const double lag = 60 / bpm / Step, taste = std::exp(-0.5 * std::pow(std::log2(bpm / 118) / 0.75, 2));
            const double score = (same(lag) + 0.7 * same(2 * lag) + 0.7 * same(4 * lag)) * taste;
            if (score > best) { best = score; wide = lag; }
        }
        if (wide == 0) return;

        auto grid = [&](double p, double at) {
            double sum = 0;
            int n = 0;
            for (double t = at; t < count - 1; t += p, n++) {
                const int i = (int)t;
                sum += part[i] + (part[i + 1] - part[i]) * (t - i);
            }
            return n == 0 ? 0 : sum / n;
        };
        double place = 0;
        best = -1;
        auto meet = [&](double p, double at) { if (const double s = grid(p, at); s > best) { best = s; period = p; place = at; } };
        for (double p = wide * 0.975; p <= wide * 1.025; p += wide * 0.0008) for (double at = 0; at < p; at += 1) meet(p, at);
        for (double width = 0.0008; width > 0.00002; width /= 2) {
            const double p0 = period, at0 = place;
            for (int i = -2; i <= 2; i++) for (int k = -2; k <= 2; k++) if (at0 + k * width * 300 >= 0) meet(p0 * (1 + i * width / 2), at0 + k * width * 300);
        }
        sureness = best / mean;
        period *= Step;
        beat0 = (from + place) * Step;

        double scores[4] = {};
        for (int k = (int)std::ceil((from * Step - beat0) / period); time(k) < (from + count) * Step - period; k++) {
            if (time(k) < period) continue;
            scores[(k % 4 + 4) % 4] += peak(bass, time(k)) * 0.4 + 6 * (1 - alike(notes(time(k) - 2 * period, time(k)), notes(time(k), time(k) + 2 * period)));
        }
        bar = (int)(std::max_element(scores, scores + 4) - scores);
    }

    static float peak(const Floats& of, double time) {
        float best = 0;
        for (int i = (int)(time / Step) - 2; i <= (int)(time / Step) + 3; i++) if (i >= 0 && i < (int)of.size()) best = std::max(best, of[i]);
        return best;
    }

public:
    const float* const samples;
    const int frames, rate;
    const int64_t from; // the frame of the song the piece begins with
    const double seconds;
    double begin = 0, end = 0, loudness = 0;
    bool runsOut = false, runsIn = false;
    Floats level, voice, voiceLevel;
    double period = 0, beat0 = 0, sureness = 0;
    int bar = 0;

    Side(const float* stereo, int count, int64_t first, int hz, bool last) : isEnd(last), samples(stereo), frames(count), rate(hz), from(first), seconds(count / (double)hz) {
        const int steps = (int)(seconds / Step);
        level.resize(steps);
        voiceLevel.resize(steps);
        envelope(samples, frames, level);
        Floats sorted = level;
        std::sort(sorted.begin(), sorted.end());
        loudness = sorted[(int)(steps * 0.8)];
        const double floor = std::max(loudness * 0.02, 0.0015);
        int a = 0, b = steps - 1;
        while (a < steps - 1 && level[a] < floor) a++;
        while (b > a && level[b] < floor) b--;
        begin = a * Step;
        end = (b + 1) * Step;
        runsOut = seconds - end < 0.05 && mean(level, seconds - 0.3, seconds) > loudness * 0.2;
        runsIn = begin < 0.05 && mean(level, 0, 0.3) > loudness * 0.1;
        spectrum(steps);
        usual = mean(onset, begin, end);
        findBeats();
    }

    void listen(const Voices& voices) {
        if (!voices) return;
        const double a = isEnd ? end - LongestSeconds - MostDropped : begin - 0.5, b = isEnd ? end + 0.5 : begin + LongestSeconds + 6;
        const int first = std::max(0, (int)(a * rate)), last = std::min(frames, (int)(b * rate));
        const Floats part = voices(samples + 2 * first, last - first);
        if ((int)part.size() != 2 * (last - first)) return;
        voice.assign(2 * (size_t)frames, 0);
        std::copy(part.begin(), part.end(), voice.begin() + 2 * first);
        envelope(voice.data(), frames, voiceLevel);
        for (size_t i = 0; i < voiceLevel.size(); i++) if (voiceLevel[i] < std::max(loudness * 0.12, level[i] * 0.2)) voiceLevel[i] = 0;
    }

    double time(double beat) const { return beat0 + beat * period; }
    double beatAt(double time) const { return (time - beat0) / period; }
    int barAfter(double time) const {
        int k = (int)std::ceil(beatAt(time) - 1e-6);
        while ((k % 4 + 4) % 4 != bar) k++;
        return k;
    }

    static double mean(const Floats& of, double from, double to) {
        const int a = std::max(0, (int)(from / Step)), b = std::min((int)of.size(), (int)std::ceil(to / Step));
        double sum = 0;
        for (int i = a; i < b; i++) sum += of[i] * of[i];
        return b > a ? std::sqrt(sum / (b - a)) : 0;
    }
    double sings(double from, double to) const {
        const int a = std::max(0, (int)(from / Step)), b = std::min((int)voiceLevel.size(), (int)(to / Step));
        int n = 0;
        for (int i = a; i < b; i++) if (voiceLevel[i] > 0) n++;
        return n * Step;
    }
    double drums(double from, double to) const { return usual > 0 ? std::min(1.0, mean(onset, from, to) / usual) : 0; }
    bool swings() const { return sureness > 2.2; }
    bool singsAt(double time) const { const int i = (int)(time / Step); return i >= 0 && i < (int)voiceLevel.size() && voiceLevel[i] > 0; }

    using Notes = std::vector<double>;
    Notes notes(double from, double to) const {
        Notes sum(12);
        const int a = std::max(0, (int)(from / Step / ChromaSteps)), b = std::min((int)chroma.size(), std::max(a + 1, (int)(to / Step / ChromaSteps)));
        for (int i = a; i < b; i++) for (int n = 0; n < 12; n++) sum[n] += chroma[i][n];
        return sum;
    }
    static double alike(const Notes& x, const Notes& y) {
        double mx = 0, my = 0, xy = 0, xx = 1e-12, yy = 1e-12;
        for (int n = 0; n < 12; n++) { mx += x[n] / 12; my += y[n] / 12; }
        for (int n = 0; n < 12; n++) { xy += (x[n] - mx) * (y[n] - my); xx += (x[n] - mx) * (x[n] - mx); yy += (y[n] - my) * (y[n] - my); }
        return std::max(0.0, xy / std::sqrt(xx * yy));
    }
};

struct Plan { bool onBeat; double start, meet, length; int beats; double fold, cost, clash; };
struct Gains { double out, in; };

inline Gains curves(bool onBeat, double at, double before) {
    if (at >= 1) return {0, 1};
    const bool early = onBeat || before > 0;
    const double leave = smooth(early ? (at - 0.25) / 0.75 : at), come = smooth(early ? (at + before) / (0.7 + before) : at);
    return {std::cos(leave * Pi / 2), std::sin(come * Pi / 2)};
}

inline std::optional<Plan> choose(const Side& a, const Side& b, const std::function<void()>& check) {
    std::optional<Plan> best;
    double fold = 1, stretch = std::numeric_limits<double>::max();
    if (a.period > 0 && b.period > 0)
        for (const double f : {1.0, 2.0, 0.5}) if (const double s = std::abs(std::log(b.period * f / a.period)); s < stretch) { fold = f; stretch = s; }
    const bool together = a.swings() && b.swings() && stretch < MostStretch;

    auto attempt = [&](Plan p) {
        const double over = p.start + p.length;
        double cost = p.cost, clash = 0, rough = 0, hole = 0, fight = 0, dropped = 0;
        for (double t = over; t < a.end; t += 0.1) dropped += 0.1 * std::min(1.0, Side::mean(a.level, t, t + 0.1) / a.loudness);
        cost += 0.12 * dropped + 1.2 * a.sings(over, a.end);
        if (dropped > MostDropped) return;
        cost += 0.7 * a.sings(p.start + p.length * 0.6, over);
        const double pace = p.onBeat ? b.period * p.fold / a.period : 1, ahead = (p.meet - b.begin) / pace;
        if (p.start - ahead < a.begin + 2 || ahead + p.length > LongestSeconds) return;
        const int parts = std::clamp((int)((ahead + p.length) / 0.9), 6, 24);
        const double wide = (ahead + p.length) / parts / 2;
        for (int i = 0; i < parts; i++) {
            const double time = -ahead + (2 * i + 1) * wide, ta = p.start + time, tb = p.meet + time * pace;
            const Gains g = curves(p.onBeat, time / p.length, ahead / p.length);
            const double la = Side::mean(a.level, ta - wide, ta + wide) * g.out / a.loudness, lb = Side::mean(b.level, tb - wide, tb + wide) * g.in / b.loudness;
            if (a.singsAt(ta) && b.singsAt(tb)) clash += 2 * wide;
            const double both = std::min(1.0, 2 * std::min(la, lb));
            rough += both * (1 - Side::alike(a.notes(ta - wide, ta + wide), b.notes(tb - wide, tb + wide))) * 2 * wide;
            if (!p.onBeat && a.period > 0 && b.period > 0) fight += both * a.drums(ta - wide, ta + wide) * b.drums(tb - wide, tb + wide) * 2 * wide;
            hole += std::max(0.0, 0.6 - std::sqrt(la * la + lb * lb)) * 2 * wide;
        }
        hole += 0.5 * std::max(0.0, 0.5 - Side::mean(b.level, p.meet + p.length * pace, p.meet + p.length * pace + 3) / b.loudness) * 3;
        cost += 0.45 * clash + 0.09 * rough + 0.6 * hole + 0.5 * std::max(0.0, fight - 0.5);
        cost -= 0.38 * std::log2(1 + p.length / 2);
        cost += 0.035 * std::max(0.0, a.end - over);
        if (!best || cost < best->cost) { p.cost = cost; p.clash = clash; best = p; }
    };

    if (together) {
        const int bar = b.barAfter(b.begin - 0.05);
        for (const int beats : {4, 8, 16, 32}) {
            const double length = beats * a.period;
            if (length < 1.9 || length > LongestSeconds) continue;
            check();
            for (int meet = bar; meet <= bar + 24 && b.time(meet) - b.begin < 14 && b.time(meet) + beats * b.period * fold <= b.seconds - 2; meet += fold == 0.5 ? 8 : 4)
                for (int k = a.barAfter(std::max(a.begin + 2, a.end - MostDropped - length)); a.time(k) + length <= a.end + a.period * 0.6; k += 4)
                    attempt({true, a.time(k), b.time(meet), length, beats, fold, 0.35 * stretch / MostStretch, 0});
        }
    }
    for (const double length : {1.2, 2.5, 4.0, 6.0, 9.0}) {
        if (b.begin + length > b.seconds - 2) continue;
        check();
        const double from = std::max(a.begin + 2, a.end - MostDropped - length);
        const double lead = a.swings() && b.swings() ? b.time(std::ceil(b.beatAt(b.begin - 0.05))) - b.begin : 0;
        for (double t = a.swings() ? a.time(std::ceil(a.beatAt(from + lead))) - lead : from; t + length <= a.end + 0.3; t += a.swings() ? a.period : 0.5)
            for (double under = 0; under <= 9; under += 1.5) attempt({false, t, b.begin + under, length, 0, 1, together ? 1.1 : 0.4, 0});
    }
    return best;
}

struct Stems { Floats band, voice; int64_t next; };

template <class Where> Stems stretch(const Side& s, int rate, int frames, int64_t from, Where place) {
    Stems out{Floats(2 * (size_t)frames), Floats(2 * (size_t)frames), 0};
    const float* source = s.samples;
    const float* sung = s.voice.empty() ? nullptr : s.voice.data();
    const int64_t total = s.frames;
    const int splice = rate / 50, search = rate / 90, off = rate / 110;
    int64_t at = from, old = 0;
    int fade = 0;
    for (int f = 0; f < frames; f++) {
        if (fade == 0 && f % 256 == 0 && std::abs(place(f) - at) > off) {
            const int64_t want = (int64_t)std::nearbyint(place(f));
            double best = -std::numeric_limits<double>::max();
            int64_t to = want;
            for (int d = -search; d <= search; d += 2) {
                const int64_t c = want + d;
                if (c < 0 || c + splice >= total || at + splice >= total || at < 0) continue;
                double xy = 0, xx = 1e-9, yy = 1e-9;
                for (int i = 0; i < splice; i += 4) {
                    const double x = source[2 * (at + i)] + source[2 * (at + i) + 1], y = source[2 * (c + i)] + source[2 * (c + i) + 1];
                    xy += x * y; xx += x * x; yy += y * y;
                }
                const double fit = xy / std::sqrt(xx * yy) - 0.15 * std::abs(d) / search;
                if (fit > best) { best = fit; to = c; }
            }
            old = at; at = to; fade = splice;
        }
        const float up = fade > 0 ? 0.5f - 0.5f * std::cos((float)Pi * (splice - fade) / splice) : 1;
        for (int c = 0; c < 2; c++) {
            float whole = 0, voice = 0;
            auto add = [&](int64_t i, float gain) {
                if (i < 0 || i >= total) return;
                whole += gain * source[2 * i + c];
                if (sung) voice += gain * sung[2 * i + c];
            };
            add(at, up);
            if (fade > 0) add(old, 1 - up);
            out.band[2 * f + c] = whole - voice;
            out.voice[2 * f + c] = voice;
        }
        at++;
        if (fade > 0) { old++; fade--; }
    }
    out.next = at;
    return out;
}

inline Floats bassOf(const Floats& stereo, int rate) {
    Floats low = stereo;
    const double w = std::tan(Pi * 160 / rate), n = 1 / (1 + std::sqrt(2.0) * w + w * w), b0 = w * w * n, a1 = 2 * (w * w - 1) * n, a2 = (1 - std::sqrt(2.0) * w + w * w) * n;
    for (int c = 0; c < 2; c++) {
        double z1 = 0, z2 = 0;
        auto step = [&](float& s) {
            const double y = b0 * s + z1;
            z1 = 2 * b0 * s - a1 * y + z2;
            z2 = b0 * s - a2 * y;
            s = (float)y;
        };
        for (int64_t i = c; i < (int64_t)low.size(); i += 2) step(low[i]);
        z1 = z2 = 0;
        for (int64_t i = (int64_t)low.size() - 2 + c; i >= 0; i -= 2) step(low[i]);
    }
    return low;
}

inline void reverberate(Floats& stereo, int rate) {
    constexpr double ms[8] = {29.7, 37.1, 41.1, 43.7, 53.3, 59.9, 67.7, 73.1};
    Floats lines[8];
    float keep[8], soft[8] = {}, now[8] = {};
    size_t at[8] = {};
    for (int k = 0; k < 8; k++) { lines[k].resize((int)(ms[k] * rate / 1000)); keep[k] = (float)std::pow(10, -3 * ms[k] / 1000 / 1.9); }
    for (size_t i = 0; i < stereo.size(); i += 2) {
        float sum = 0;
        for (int k = 0; k < 8; k++) { soft[k] += 0.55f * (lines[k][at[k]] - soft[k]); now[k] = soft[k]; sum += now[k]; }
        sum *= 0.25f;
        for (int k = 0; k < 8; k++) {
            lines[k][at[k]] = (now[k] - sum) * keep[k] + stereo[i + (k & 1)] * 0.5f;
            if (++at[k] == lines[k].size()) at[k] = 0;
        }
        stereo[i] = now[0] + now[2] - now[4] + now[6];
        stereo[i + 1] = now[1] - now[3] + now[5] + now[7];
    }
}

inline void evenOut(Floats& mix, int rate, double from, double to) {
    if (from <= 0 || to <= 0) return;
    const int step = rate / 20, count = (int)(mix.size() / 2 / step);
    if (count < 8) return;
    std::vector<double> level(count), gain(count + 1);
    for (int i = 0; i < count; i++) {
        double sum = 0;
        for (int64_t k = 2 * (int64_t)i * step; k < 2 * (int64_t)(i + 1) * step; k++) sum += mix[k] * mix[k];
        level[i] = sum / (2 * step);
    }
    for (int i = 0; i < count; i++) {
        double sum = 0;
        int n = 0;
        for (int k = std::max(0, i - 8); k <= std::min(count - 1, i + 8); k++, n++) sum += level[k];
        const double want = std::log(from) + (std::log(to) - std::log(from)) * i / (count - 1);
        const double db = std::clamp((want - 0.5 * std::log(sum / n + 1e-12)) * 8.686, -5.0, 4.0);
        gain[i] = db * 0.8 * smooth(std::min(i, count - 1 - i) / 12.0);
    }
    for (int pass = 0; pass < 3; pass++) for (int i = 1; i < count - 1; i++) gain[i] = (gain[i - 1] + 2 * gain[i] + gain[i + 1]) / 4;
    gain[count] = 0;
    for (size_t f = 0; f < mix.size() / 2; f++) {
        const int i = std::min(count - 1, (int)(f / step));
        const float g = (float)std::pow(10, (gain[i] + (gain[i + 1] - gain[i]) * (double)(f % step) / step) / 20);
        mix[2 * f] *= g;
        mix[2 * f + 1] *= g;
    }
}

inline Transition render(const Side& a, const Side& b, const Plan& p, int rate) {
    const double ahead = p.meet - b.begin, slow = p.onBeat ? a.period : 1, fast = p.onBeat ? b.period * p.fold : 1;
    const double before = ahead / fast, beats = p.onBeat ? p.beats : p.length;
    constexpr int grain = 64;
    const bool echo = !p.onBeat && Side::mean(a.level, p.start + p.length * 0.5, p.start + p.length) > a.loudness * 0.3;
    const double after = p.onBeat ? 0.5 / fast : echo ? 1.8 : 0.12;
    struct Point { double a, b, x; };
    std::vector<Point> places;
    for (double x = -before; x < beats + after;) {
        places.push_back({p.start + x * slow, p.meet + x * fast, x});
        x += grain / (double)rate / (slow * std::pow(fast / slow, smooth(x / std::max(0.5, beats - 0.5))));
    }
    const int last = (int)places.size() - 1, frames = (int)places.size() * grain;
    auto spot = [&](int frame, double Point::* of) {
        const int i = std::min(last, frame / grain), j = std::min(last, i + 1);
        return places[i].*of + (places[j].*of - places[i].*of) * (frame % grain / (double)grain);
    };

    const int64_t cut = (int64_t)std::nearbyint(places[0].a * rate);
    const Stems one = stretch(a, rate, frames, cut, [&](int f) { return spot(f, &Point::a) * rate; });
    const Stems two = stretch(b, rate, frames, (int64_t)std::nearbyint(places[0].b * rate), [&](int f) { return spot(f, &Point::b) * rate; });

    const double swap = p.onBeat ? (p.beats >= 8 ? std::nearbyint(p.beats / 8.0) * 4 : 2) : beats / 2, hand = p.onBeat ? 1 : std::min(0.5, beats / 3);
    double turn = beats * 0.6;
    if (!a.voice.empty()) for (const Point& at : places) if (at.x > beats * 0.25 && at.x < turn && !a.singsAt(at.a) && b.singsAt(at.b)) { turn = at.x; break; }

    const Floats lowA = bassOf(one.band, rate), lowB = bassOf(two.band, rate);
    const double wasA = Side::mean(a.level, places[0].a - 4, places[0].a), isB = Side::mean(b.level, places[last].b, places[last].b + 4);
    const double level = std::clamp(wasA > 0 && isB > 0 ? wasA / isB : 1, 0.55, 1.8);
    const double each = last > 0 ? (places[last].x - places[0].x) / last : 0;

    Transition out;
    Floats& mix = out.samples;
    mix.resize(2 * (size_t)frames);
    Floats room(echo ? mix.size() : 0);
    for (int f = 0; f < frames; f++) {
        const double t = places[f / grain].x + f % grain / (double)grain * each;
        const Gains g = curves(p.onBeat, t / beats, before / beats);
        const double h = smooth((t - swap) / hand + 0.5) * Pi / 2;
        const double lowOut = t >= beats ? 0 : std::cos(h) * std::min(1.0, g.out * 1.6), lowIn = t >= beats ? 1 : std::sin(h);
        const double voiceOut = a.voice.empty() ? g.out : t >= beats ? 0 : std::min(1.0, 1 - smooth((t - turn) / (p.onBeat ? 1.5 : 0.6) + 0.2));
        const double voiceIn = b.voice.empty() ? g.in : std::max(smooth((t - turn) / (p.onBeat ? 1 : 0.5) + 0.6), t >= beats ? 1.0 : 0.0) * std::max(g.in, 0.9);
        const double even = std::exp(std::log(level) * (1 - smooth(t / beats)));
        for (int c = 0; c < 2; c++) {
            const size_t i = 2 * (size_t)f + c;
            if (echo) room[i] = (float)((one.band[i] - lowA[i] + one.voice[i]) * g.out * smooth(t / beats * 1.5));
            mix[i] = (float)((one.band[i] - lowA[i]) * g.out + lowA[i] * lowOut + one.voice[i] * voiceOut
                             + even * ((two.band[i] - lowB[i]) * g.in + lowB[i] * lowIn + two.voice[i] * voiceIn));
        }
    }
    if (echo) {
        reverberate(room, rate);
        const int fadeFrom = frames - (int)(1.2 * rate);
        for (int f = 0; f < frames; f++) {
            const float g = (float)(0.22 * (1 - smooth((f - fadeFrom) / (double)(frames - fadeFrom - 256))));
            mix[2 * f] += g * room[2 * f];
            mix[2 * f + 1] += g * room[2 * f + 1];
        }
    }
    evenOut(mix, rate, wasA, isB);

    for (int f = 0; f < frames; f += 2048) {
        const bool second = places[f / grain].x >= std::min(turn, beats * 0.5);
        out.places.push_back({f, second, second ? b.from + (int64_t)(spot(f, &Point::b) * rate) : a.from + (int64_t)(spot(f, &Point::a) * rate)});
    }
    out.cut = a.from + cut;
    out.resume = b.from + two.next;
    out.onBeat = p.onBeat;
    out.beats = p.beats;
    out.firstBpm = a.period > 0 ? 60 / a.period : 0;
    out.secondBpm = b.period > 0 ? 60 / b.period / p.fold : 0;
    out.clash = p.clash;
    return out;
}
} // namespace detail

/// Stereo pieces: the end of the first song, beginning with its frame `firstFrom`, and the beginning of the second. `joined`: the
/// songs follow each other on an album. Nothing when they are best played one after the other. Throws Cancelled.
inline std::optional<Transition> make(const float* first, int firstFrames, int64_t firstFrom, const float* second, int secondFrames, int64_t secondFrom,
                                      int rate, const Voices& voices, bool joined, const std::atomic<bool>* stop = nullptr) {
    auto check = [stop] { if (stop && stop->load()) throw Cancelled(); };
    if (firstFrames < rate * 6 || secondFrames < rate * 6) return {};
    detail::Side a(first, firstFrames, firstFrom, rate, true);
    check();
    detail::Side b(second, secondFrames, secondFrom, rate, false);
    if (a.loudness < 1e-4 || b.loudness < 1e-4) return {};
    if (joined && a.runsOut && b.runsIn) return {};
    check();
    a.listen(voices);
    check();
    b.listen(voices);
    const auto plan = detail::choose(a, b, check);
    check();
    if (!plan) return {};
    return detail::render(a, b, *plan, rate);
}

/// Takes the voice out of a whole piece at once. `Cutter` is voice::Separator.
template <class Cutter> Floats splitVoice(Cutter& cutter, const float* stereo, int frames, const std::atomic<bool>* stop) {
    constexpr int keep = 40, before = 12, looks = 64;
    const int hop = cutter.hop, span = cutter.span();
    Floats mix(2 * (size_t)span), piece(2 * (size_t)(looks + 1) * hop), voice(2 * (size_t)frames);
    cutter.reset();
    for (int64_t next = -3; next * hop < frames; next += keep) {
        if (stop && stop->load()) throw Cancelled();
        const int64_t from = (next - before) * hop, start = std::max<int64_t>(0, from), count = std::min<int64_t>(frames, from + span) - start;
        std::fill(mix.begin(), mix.end(), 0.f);
        if (count > 0) std::copy(stereo + 2 * start, stereo + 2 * (start + count), mix.begin() + 2 * (start - from));
        cutter.run(mix.data(), before, keep, piece.data());
        const int64_t first = std::max<int64_t>(0, next * hop), got = std::min<int64_t>(frames, (next + keep) * hop) - first;
        if (got > 0) std::copy(piece.begin() + 2 * (first - next * hop), piece.begin() + 2 * (first - next * hop + got), voice.begin() + 2 * first);
    }
    return voice;
}
} // namespace mix
