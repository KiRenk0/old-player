#include "include/CVoice.h"
#include "../../../../shared/sing/voice.h"

struct OPVoice { voice::Separator separator; };

OPVoice* op_voice_open(const void* data, size_t size, int rate) {
    try { return new OPVoice{voice::Separator(static_cast<const uint8_t*>(data), size, rate)}; } catch (...) { return nullptr; }
}
void op_voice_close(OPVoice* v) { delete v; }
int op_voice_hop(const OPVoice* v) { return v->separator.hop; }
void op_voice_reset(OPVoice* v) { v->separator.reset(); }
void op_voice_run(OPVoice* v, const float* mix, int first, int count, float* out) { v->separator.run(mix, first, count, out); }
int op_voice_mask(const void* data, size_t size, const float* magnitudes, float* mask) {
    try { voice::VoiceNet(static_cast<const uint8_t*>(data), size).run(magnitudes, mask); return 1; } catch (...) { return 0; }
}
