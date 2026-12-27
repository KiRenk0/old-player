#include "include/CMedia.h"
#include "../../../../shared/media/encoder.h"
#include <taglib/fileref.h>
#include <taglib/tpropertymap.h>
#include <taglib/tvariant.h>
#include <optional>

namespace {
thread_local std::string errorText;

// A C++ exception must never unwind through a Swift caller.
template<class T, class F> T attempt(T failed, F act) {
    try { return act(); }
    catch (const media::Failure& e) { errorText = e.text; }
    catch (...) { errorText = "媒体文件操作失败\nMedia file operation failed"; }
    return failed;
}

// TagLib's own split only steps over the first character of the separator: "A / B" would become "A" and "/ B".
TagLib::StringList people(const std::string& text) {
    TagLib::StringList all;
    const std::string between = " / ";
    for (size_t from = 0; from < text.size();) {
        const auto to = std::min(text.find(between, from), text.size());
        if (to > from) all.append(TagLib::String(text.substr(from, to - from), TagLib::String::UTF8));
        from = to + between.size();
    }
    return all;
}

constexpr auto badTags = "这个格式无法保存所选标签\nThis format cannot store the selected tags";
}

struct OPMReader {
    std::string path, print;
    media::Decoder decoder;
    std::optional<std::vector<std::string>> pairs;
    TagLib::ByteVector art;

    OPMReader(const char* name, int fd, bool strict)
        : path(name), decoder(std::make_unique<media::FileInput>(fd), name, strict) { decoder.open(); }

    // TagLib knows how to spell a tag's name for each format. FFmpeg also reads formats TagLib cannot open.
    void loadTags() {
        if (pairs) return;
        TagLib::FileRef file(path.c_str(), false);
        if (file.isNull()) { pairs = decoder.tags(); return; }
        pairs.emplace();
        for (const auto& [key, values] : file.properties()) {
            pairs->push_back(key.to8Bit(true));
            pairs->push_back(values.toString(" / ").to8Bit(true));
        }
    }
};

const char* opm_error() { return errorText.c_str(); }
OPMReader* opm_open(const char* path, int strict) {
    return attempt<OPMReader*>(nullptr, [&] {
        const int fd = ::open(path, O_RDONLY | O_CLOEXEC);
        if (fd < 0) throw media::failure(AVERROR(errno), "无法打开文件", "Cannot open the file");
        auto reader = std::make_unique<OPMReader>(path, fd, strict != 0);
        if (reader->decoder.outRate <= 0 || reader->decoder.outChannels <= 0 || reader->decoder.outChannels > 64 ||
            !std::isfinite(reader->decoder.seconds) || reader->decoder.seconds >= double(INT64_MAX) / 1000)
            throw media::Failure{"音频格式无效\nInvalid audio format"};
        return reader.release();
    });
}
void opm_close(OPMReader* r) { delete r; }
OPMInfo opm_info(OPMReader* r) {
    auto& d = r->decoder;
    return {d.sampleRate, d.channels, d.bits, d.dsd, d.lossless, d.outRate, d.seconds, d.bitRate};
}
const char* opm_codec(OPMReader* r) { return r->decoder.codecName; }
int opm_damage(OPMReader* r) { return r->decoder.damage(); }
const uint8_t* opm_streaminfo(OPMReader* r) { return r->decoder.streamInfo(); }
void opm_configure(OPMReader* r, int rate, int channels) { r->decoder.configure(rate, channels); }
int opm_seek(OPMReader* r, double seconds) {
    return attempt(-1, [&] { r->decoder.seek(seconds); return 0; });
}
int opm_read(OPMReader* r, float* out, int samples) {
    return attempt(-1, [&] { return r->decoder.read(out, samples); });
}
const char* opm_fingerprint(OPMReader* r, double start) {
    return attempt<const char*>(nullptr, [&] {
        r->print = media::fingerprint(r->decoder, start);
        return r->print.c_str();
    });
}
const char* opm_tag_at(OPMReader* r, size_t index) {
    return attempt<const char*>(nullptr, [&] {
        r->loadTags();
        return index < r->pairs->size() ? (*r->pairs)[index].c_str() : nullptr;
    });
}
const uint8_t* opm_picture(OPMReader* r, size_t* size) {
    return attempt<const uint8_t*>(nullptr, [&]() -> const uint8_t* {
        if (auto packet = r->decoder.picture()) { *size = size_t(packet->size); return packet->data; }
        TagLib::FileRef file(r->path.c_str(), false);
        if (file.isNull()) return nullptr;
        for (const auto& pic : file.complexProperties("PICTURE")) {
            const bool front = pic.value("pictureType").toString() == "Front Cover";
            if (front || r->art.isEmpty()) r->art = pic.value("data").toByteVector();
            if (front) break;
        }
        *size = r->art.size();
        return reinterpret_cast<const uint8_t*>(r->art.data());
    });
}

struct OPMWriter { media::Encoder encoder; };
OPMWriter* opm_create(const char* path, const char* format, int rate, int channels, int bits, const char* quality) {
    return attempt<OPMWriter*>(nullptr, [&] { return new OPMWriter{{path, format, rate, channels, bits, quality}}; });
}
int opm_write(OPMWriter* w, const float* samples, int count) {
    return attempt(-1, [&] { w->encoder.write(samples, count); return 0; });
}
int opm_finish(OPMWriter* w) { return attempt(-1, [&] { w->encoder.finish(); return 0; }); }
void opm_free(OPMWriter* w) { delete w; }

struct OPMLibrary {
    TagLib::FileRef file;
    TagLib::PropertyMap fields;
    explicit OPMLibrary(const char* path) : file(path, false) {
        if (file.isNull()) throw media::Failure{badTags};
        fields = file.properties();
    }
};
OPMLibrary* opm_edit(const char* path) {
    return attempt<OPMLibrary*>(nullptr, [&] { return new OPMLibrary(path); });
}
int opm_set(OPMLibrary* f, const char* key, const char* value) {
    return attempt(-1, [&] {
        const TagLib::String k(key, TagLib::String::UTF8), v(value, TagLib::String::UTF8);
        if (v.isEmpty()) f->fields.erase(k);
        else {
            const bool many = k == "ARTIST" || k == "ALBUMARTIST" || k == "COMPOSER" || k == "GENRE";
            if (!f->fields.replace(k, many ? people(value) : TagLib::StringList(v)))
                throw media::Failure{badTags};
        }
        return 0;
    });
}
int opm_cover(OPMLibrary* f, const uint8_t* data, size_t size) {
    return attempt(-1, [&] {
        TagLib::List<TagLib::VariantMap> pictures;
        if (size) {
            if (!data || size > UINT_MAX) throw media::Failure{badTags};
            TagLib::VariantMap pic;
            pic["data"] = TagLib::ByteVector(reinterpret_cast<const char*>(data), static_cast<unsigned>(size));
            pic["description"] = "";
            pic["pictureType"] = "Front Cover";
            pic["mimeType"] = size >= 8 && !memcmp(data, "\x89PNG\r\n\x1A\n", 8) ? "image/png" : "image/jpeg";
            pictures.append(pic);
        }
        if (!f->file.setComplexProperties("PICTURE", pictures)) throw media::Failure{badTags};
        return 0;
    });
}
int opm_save(OPMLibrary* f) {
    return attempt(-1, [&] {
        if (!f->file.setProperties(f->fields).isEmpty() || !f->file.save()) throw media::Failure{badTags};
        return 0;
    });
}
void opm_release(OPMLibrary* f) { delete f; }
