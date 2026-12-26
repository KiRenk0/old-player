// Holds shared/sing/voice.h against the answers of ONNX Runtime, on a PC or on a phone through adb:
//   clang++ -O3 -ffp-contract=fast -std=c++20 -o voice-check native/voice-check.cpp && voice-check shared/sing/voice.bin shared/testdata/voice.json
#include "../shared/sing/voice.h"
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <iterator>
#include <string>
static std::vector<double> numbers(const std::string& s, const char* key) { // every number up to the end of the list or value
    std::vector<double> out;
    int depth = 0;
    for (size_t i = s.find(key) + strlen(key); i < s.size(); i++) {
        if (s[i] == '[') depth++;
        else if (s[i] == ']') { if (--depth <= 0) break; }
        else if (s[i] == '-' || isdigit(s[i])) { char* end; out.push_back(strtod(s.c_str() + i, &end)); i = end - s.c_str() - 1; if (depth == 0) break; }
    }
    return out;
}
static std::string file(const char* name) { std::ifstream f(name, std::ios::binary); return {std::istreambuf_iterator<char>(f), {}}; }
int main(int, char** arg) {
    const std::string model = file(arg[1]), json = file(arg[2]);
    voice::VoiceNet net((const uint8_t*)model.data(), model.size());
    voice::Floats mags(voice::Size), mask(voice::Size);
    for (int c = 0; c < 2; c++) for (int t = 0; t < 64; t++) for (int f = 0; f < 1024; f++)
        mags[(c * 64 + t) * 1024 + f] = (float)(40 * std::abs(std::sin(.013 * (f + 1) * (1 + .3 * c) + .21 * t)) * std::exp(-f / 220.0));
    net.run(mags.data(), mask.data());
    const auto start = std::chrono::steady_clock::now();
    for (int i = 0; i < 5; i++) net.run(mags.data(), mask.data());
    const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - start).count() / 5;
    const auto at = numbers(json, "\"at\":"), want = numbers(json, "\"mask\":");
    double worst = 0;
    for (size_t i = 0; i < want.size(); i++) worst = std::max(worst, std::abs(mask[(size_t)((at[3 * i] * 64 + at[3 * i + 1]) * 1024 + at[3 * i + 2])] - want[i]));
    // With one ear silent and a steady tone in the other, what comes out must stay in place: same phase, no drift.
    voice::Separator cut((const uint8_t*)model.data(), model.size(), 48000);
    voice::Floats mix(cut.span() * 2), out(64 * cut.hop * 2);
    for (int i = 0; i < cut.span(); i++) mix[2 * i] = (float)(.3 * std::sin(i * .05) + .2 * std::sin(i * .1));
    cut.run(mix.data(), 0, 60, out.data());
    double cross = 0, own = 0, power = 0, right = 0;
    for (int i = 20 * cut.hop; i < 40 * cut.hop; i++) { cross += out[2 * i] * mix[2 * i]; own += out[2 * i] * out[2 * i]; power += mix[2 * i] * mix[2 * i]; right = std::max(right, (double)std::abs(out[2 * i + 1])); }
    printf("%zu answers, largest difference %.2e, %.0f ms for 743 ms of new music; tone in place %.4f, other ear %.1e\n", want.size(), worst, ms, cross / std::sqrt(own * power), right);
    return want.size() == 120 && worst < 1e-3 && right < 1e-3 ? 0 : 1;
}
