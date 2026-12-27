#include <jni.h>
#include <errno.h>
#include <linux/usbdevice_fs.h>
#include <sys/ioctl.h>
#include <stdlib.h>
#include <string.h>
#include <android/log.h>

#define TAG "OldPlayerUsb"
#define MAX_ISO_PACKETS 16

struct UsbIsoSession {
    int fd;
    int endpoint;
    int max_packet_size;
    int frame_bytes;
    int sample_rate;
};

extern "C" JNIEXPORT jlong JNICALL
Java_com_oldplayer_core_audio_UsbNative_nativeOpenIso(
        JNIEnv* /*env*/, jobject /*thiz*/,
        jint fd, jint endpoint, jint maxPacketSize, jint frameBytes, jint sampleRate) {
    if (fd < 0 || endpoint <= 0 || maxPacketSize <= 0 || frameBytes <= 0 || sampleRate <= 0) {
        return 0;
    }
    auto* s = static_cast<UsbIsoSession*>(calloc(1, sizeof(UsbIsoSession)));
    if (!s) return 0;
    s->fd = fd;
    s->endpoint = endpoint;
    s->max_packet_size = maxPacketSize;
    s->frame_bytes = frameBytes;
    s->sample_rate = sampleRate;
    __android_log_print(ANDROID_LOG_INFO, TAG, "Opened USB iso session ep=0x%x mps=%d rate=%d",
                        endpoint, maxPacketSize, sampleRate);
    return reinterpret_cast<jlong>(s);
}

extern "C" JNIEXPORT jint JNICALL
Java_com_oldplayer_core_audio_UsbNative_nativeWriteIso(
        JNIEnv* env, jobject /*thiz*/,
        jlong handle, jbyteArray data, jint offset, jint length) {
    auto* s = reinterpret_cast<UsbIsoSession*>(handle);
    if (!s || !data || offset < 0 || length <= 0) return -EINVAL;

    jbyte* src = env->GetByteArrayElements(data, nullptr);
    if (!src) return -ENOMEM;

    int remaining = length;
    int cursor = offset;
    int status = 0;

    while (remaining > 0) {
        int packets = (remaining + s->max_packet_size - 1) / s->max_packet_size;
        if (packets > MAX_ISO_PACKETS) packets = MAX_ISO_PACKETS;
        int chunk = remaining < packets * s->max_packet_size ? remaining : packets * s->max_packet_size;

        size_t urb_size = sizeof(struct usbdevfs_urb) + packets * sizeof(struct usbdevfs_iso_packet_desc);
        auto* urb = static_cast<struct usbdevfs_urb*>(calloc(1, urb_size));
        if (!urb) {
            status = -ENOMEM;
            break;
        }
        urb->type = USBDEVFS_URB_TYPE_ISO;
        urb->endpoint = static_cast<unsigned char>(s->endpoint);
        urb->flags = USBDEVFS_URB_ISO_ASAP;
        urb->buffer = src + cursor;
        urb->buffer_length = chunk;
        urb->number_of_packets = packets;

        int left = chunk;
        for (int i = 0; i < packets; i++) {
            int p = left < s->max_packet_size ? left : s->max_packet_size;
            urb->iso_frame_desc[i].length = static_cast<unsigned int>(p);
            left -= p;
        }

        if (ioctl(s->fd, USBDEVFS_SUBMITURB, urb) < 0) {
            status = -errno;
            free(urb);
            break;
        }

        struct usbdevfs_urb* reaped = nullptr;
        int reap_rc = 0;
        for (int tries = 0; tries < 250; tries++) {
            reap_rc = ioctl(s->fd, USBDEVFS_REAPURBNDELAY, &reaped);
            if (reap_rc == 0) break;
            if (errno != EAGAIN) {
                status = -errno;
                break;
            }
        }
        if (reap_rc != 0) {
            ioctl(s->fd, USBDEVFS_DISCARDURB, urb);
            if (status == 0) status = -ETIMEDOUT;
            free(urb);
            break;
        }
        if (urb->status != 0) {
            status = urb->status;
            free(urb);
            break;
        }
        free(urb);
        cursor += chunk;
        remaining -= chunk;
    }

    env->ReleaseByteArrayElements(data, src, JNI_ABORT);
    return status == 0 ? (cursor - offset) : status;
}

extern "C" JNIEXPORT void JNICALL
Java_com_oldplayer_core_audio_UsbNative_nativeCloseIso(
        JNIEnv* /*env*/, jobject /*thiz*/, jlong handle) {
    auto* s = reinterpret_cast<UsbIsoSession*>(handle);
    if (!s) return;
    __android_log_print(ANDROID_LOG_INFO, TAG, "Closed USB iso session ep=0x%x", s->endpoint);
    free(s);
}
