// Only opaque handles cross from Swift into C++. A returned string or byte range belongs to its handle.
#pragma once
#include <stdint.h>
#include <stddef.h>
#ifdef __cplusplus
extern "C" {
#endif
#pragma clang assume_nonnull begin

typedef struct OPMReader OPMReader;
typedef struct OPMWriter OPMWriter;
typedef struct OPMLibrary OPMLibrary;
typedef struct {
    int rate, channels, bits, dsd, lossless, outputRate;
    double seconds;
    int64_t bitRate;
} OPMInfo;

// Most recent failure on this thread. Two lines: Chinese and English.
const char *opm_error(void);
OPMReader * _Nullable opm_open(const char *path, int strict);
void opm_close(OPMReader *reader);
OPMInfo opm_info(OPMReader *reader);
const char *opm_codec(OPMReader *reader);
int opm_damage(OPMReader *reader);
const uint8_t * _Nullable opm_streaminfo(OPMReader *reader);
void opm_configure(OPMReader *reader, int rate, int channels);
int opm_seek(OPMReader *reader, double seconds);
int opm_read(OPMReader *reader, float *out, int samples);
const char * _Nullable opm_fingerprint(OPMReader *reader, double start);
const char * _Nullable opm_tag_at(OPMReader *reader, size_t index);
const uint8_t * _Nullable opm_picture(OPMReader *reader, size_t *size);

OPMWriter * _Nullable opm_create(const char *path, const char *format, int rate, int channels, int bits, const char *quality);
int opm_write(OPMWriter *writer, const float *samples, int count);
int opm_finish(OPMWriter *writer);
void opm_free(OPMWriter *writer);

// A handle for changes to a private copy only. No changes are saved on close.
OPMLibrary * _Nullable opm_edit(const char *path);
int opm_set(OPMLibrary *file, const char *key, const char *value);
int opm_cover(OPMLibrary *file, const uint8_t * _Nullable data, size_t size);
int opm_save(OPMLibrary *file);
void opm_release(OPMLibrary *file);

#pragma clang assume_nonnull end
#ifdef __cplusplus
}
#endif
