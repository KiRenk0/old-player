#include "include/CVoice.h"
#include "../../../../shared/mix/smartmix.h"
#include "../../../../shared/sing/voice.h"

struct OPStop { std::atomic<bool> set{false}; };
struct OPMix { mix::Transition made; };

OPStop* op_stop_new(void) { return new OPStop; }
void op_stop_set(OPStop* s) { s->set = true; }
void op_stop_free(OPStop* s) { delete s; }

OPMix* op_mix_make(const void* model, size_t size, const float* first, int firstFrames, int64_t firstFrom, const float* second, int secondFrames, int64_t secondFrom, int rate, int joined, const OPStop* stop) {
    try {
        std::unique_ptr<voice::Separator> cutter;
        const mix::Voices voices = [&](const float* stereo, int frames) -> mix::Floats {
            if (!model || size == 0) return {}; // songs can be joined without it
            if (!cutter) cutter = std::make_unique<voice::Separator>(static_cast<const uint8_t*>(model), size, rate);
            return mix::splitVoice(*cutter, stereo, frames, &stop->set);
        };
        auto t = mix::make(first, firstFrames, firstFrom, second, secondFrames, secondFrom, rate, voices, joined != 0, &stop->set);
        return t ? new OPMix{std::move(*t)} : nullptr;
    } catch (...) { return nullptr; }
}
void op_mix_free(OPMix* m) { delete m; }
OPMixFacts op_mix_facts(const OPMix* m) {
    return {m->made.cut, m->made.resume, m->made.onBeat, m->made.beats, m->made.firstBpm, m->made.secondBpm, (int)(m->made.samples.size() / 2), (int)m->made.places.size()};
}
const float* op_mix_samples(const OPMix* m) { return m->made.samples.data(); }
OPMixPlace op_mix_place(const OPMix* m, int i) { const auto& p = m->made.places[i]; return {p.at, p.second, p.itemFrame}; }
