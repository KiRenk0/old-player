// Holds shared/mix/smartmix.h against the decisions of the C# version, on a PC or on a phone through adb:
//   clang++ -O2 -std=c++20 -o mix-check native/mix-check.cpp && mix-check shared/testdata/mix.json
#include "../shared/mix/smartmix.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>

constexpr int Rate = 44100;
struct Song { mix::Floats song, voice; };

// The same made-up song as in MixTests.cs.
static Song song(double bpm, double seconds, double offset, int key, double sings, double until, double fadeOut, double drumsFrom) {
    const int frames = (int)(seconds * Rate);
    Song s{mix::Floats(2 * frames), mix::Floats(2 * frames)};
    const double beat = 60 / bpm, pi = mix::Pi;
    const int chords[4] = {0, 9, 5, 7};
    for (int i = 0; i < frames; i++) {
        const double t = i / (double)Rate - offset;
        double v = 0, w = 0;
        if (t >= 0) {
            const int n = (int)(t / beat);
            const double since = t - n * beat, root = 110 * std::pow(2, (key + chords[n / 4 % 4]) / 12.0);
            if (t >= drumsFrom) {
                v += 0.5 * std::sin(2 * pi * (50 * since + 8 * (1 - std::exp(-since * 30)))) * std::exp(-since * 14);
                const double half = std::fmod(since, beat / 2);
                v += 0.12 * std::sin(2 * pi * 7919 * half + 40 * std::sin(2 * pi * 3301 * half)) * std::exp(-half * 60);
            }
            for (const int step : {0, 4, 7}) v += 0.06 * std::sin(2 * pi * root * 2 * std::pow(2, step / 12.0) * t);
            v += 0.18 * std::sin(2 * pi * root / 2 * t) * std::exp(-std::fmod(t, 4 * beat));
            if (t >= sings && t < until) w = 0.25 * std::sin(2 * pi * root * 4 * t + 3 * std::sin(2 * pi * 5.5 * t));
        }
        const double g = fadeOut > 0 ? std::min(1.0, (seconds - i / (double)Rate) / fadeOut) : 1;
        s.song[2 * i] = (float)((v + w) * g);
        s.song[2 * i + 1] = (float)((v * 0.9 + w) * g);
        s.voice[2 * i] = s.voice[2 * i + 1] = (float)(w * g);
    }
    return s;
}

static std::vector<double> numbers(const std::string& s, size_t from, const char* key) {
    std::vector<double> out;
    int depth = 0;
    for (size_t i = s.find(key, from) + strlen(key); i < s.size(); i++) {
        if (s[i] == '[') depth++;
        else if (s[i] == ']') { if (--depth <= 0) break; }
        else if (s[i] == '-' || isdigit(s[i])) { char* end; out.push_back(strtod(s.c_str() + i, &end)); i = end - s.c_str() - 1; if (depth == 0) break; }
    }
    return out;
}

int main(int, char** arg) {
    std::ifstream f(arg[1], std::ios::binary);
    const std::string json{std::istreambuf_iterator<char>(f), {}};
    int wrong = 0, cases = 0;
    for (size_t at = json.find("\"name\""); at != std::string::npos; at = json.find("\"name\"", at + 1), cases++) {
        const auto in = numbers(json, at, "\"input\":");
        const std::string name = json.substr(at + 9, json.find('"', at + 9) - at - 9);
        Song a = song(in[0], 40, 0.1, 0, 0, in[1], in[2], 0), b = song(in[3], 40, 0.3, (int)in[5], in[4], 40, 0, in[6]);
        const bool joined = in[7] != 0;
        if (joined) for (auto* v : {&b.song, &b.voice}) v->erase(v->begin(), v->begin() + (int)(0.6 * Rate));
        const auto voices = [&](const float* p, int frames) {
            const Song& s = p >= a.song.data() && p < a.song.data() + a.song.size() ? a : b;
            const auto from = s.voice.begin() + (p - s.song.data());
            return mix::Floats(from, from + 2 * frames);
        };
        const auto start = std::chrono::steady_clock::now();
        const auto t = mix::make(a.song.data(), (int)a.song.size() / 2, 1000000, b.song.data(), (int)b.song.size() / 2, 0, Rate, voices, joined);
        const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count();
        const size_t end = json.find("\"name\"", at + 1), none = json.find("\"result\": null", at);
        if (none < end) { printf("%-16s %s\n", name.c_str(), t ? "WRONG: should be left alone" : "left alone, as it should be"); wrong += t ? 1 : 0; continue; }
        if (!t) { printf("%-16s WRONG: nothing\n", name.c_str()); wrong++; continue; }
        const double cut = numbers(json, at, "\"cut\":")[0], resume = numbers(json, at, "\"resume\":")[0], frames = numbers(json, at, "\"frames\":")[0], beats = numbers(json, at, "\"beats\":")[0];
        const auto want = numbers(json, at, "\"samples\":");
        double worst = 0;
        for (size_t i = 0; i < want.size(); i++) worst = std::max(worst, std::abs(want[i] - t->samples[(t->samples.size() / 2 * i / 40 + 11) * 2]));
        // A frame or two may differ in where the pieces were cut: the floats of the two are not the same to the last bit.
        const bool good = t->beats == beats && std::abs(t->cut - cut) <= 2 && std::abs(t->resume - resume) <= 2 && std::abs(t->samples.size() / 2 - frames) <= 64 && worst < 0.05;
        printf("%-16s %s %d beats, %.2f -> %.2f bpm, cut %+lld, resume %+lld, frames %+lld, samples off by %.4f at most, %.0f ms\n", name.c_str(), good ? "right:" : "WRONG:", t->beats, t->firstBpm, t->secondBpm,
               (long long)(t->cut - cut), (long long)(t->resume - resume), (long long)(t->samples.size() / 2 - frames), worst, ms);
        wrong += good ? 0 : 1;
    }
    return wrong || !cases;
}
