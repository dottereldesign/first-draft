#include <aaudio/AAudio.h>
#include <jni.h>
#include <stdint.h>
#include <time.h>
#define FN(n) Java_design_dotterel_firstdraft_pocket_StudioOutput_##n
#define STREAM ((AAudioStream *)(intptr_t)handle)

JNIEXPORT jlong JNICALL FN(open)(JNIEnv *env, jclass cls) {
    AAudioStreamBuilder *b = NULL;
    AAudioStream *s = NULL;
    if (AAudio_createStreamBuilder(&b) != AAUDIO_OK) return 0;
    AAudioStreamBuilder_setSampleRate(b, 48000);
    AAudioStreamBuilder_setChannelCount(b, 2);
    AAudioStreamBuilder_setFormat(b, AAUDIO_FORMAT_PCM_FLOAT);
    AAudioStreamBuilder_setUsage(b, AAUDIO_USAGE_MEDIA);
    AAudioStreamBuilder_setPerformanceMode(b, AAUDIO_PERFORMANCE_MODE_LOW_LATENCY);
    int result = AAudioStreamBuilder_openStream(b, &s);
    AAudioStreamBuilder_delete(b);
    if (result != AAUDIO_OK) return 0;
    if (AAudioStream_requestStart(s) != AAUDIO_OK) {
        AAudioStream_close(s);
        return 0;
    }
    return (jlong)(intptr_t)s;
}

JNIEXPORT jint JNICALL FN(write)(JNIEnv *env, jclass cls, jlong handle, jobject bytes, jint offset, jint frames) {
    float *pcm = (*env)->GetDirectBufferAddress(env,bytes);
    return AAudioStream_write(STREAM,pcm+2*offset,frames,100000000);
}

// Monotonic presentation time of stream frame zero. Never use write completion as a timestamp.
JNIEXPORT jlong JNICALL FN(origin)(JNIEnv *env, jclass cls, jlong handle) {
    int64_t frame, ns;
    if (AAudioStream_getTimestamp(STREAM,CLOCK_MONOTONIC,&frame,&ns)!=AAUDIO_OK || frame<=0) return 0;
    return ns - frame*1000000000LL/48000;
}
JNIEXPORT jint JNICALL FN(device)(JNIEnv *env, jclass cls, jlong handle) {
    return AAudioStream_getDeviceId(STREAM);
}
JNIEXPORT void JNICALL FN(close)(JNIEnv *env, jclass cls, jlong handle) {
    AAudioStream_requestStop(STREAM);
    AAudioStream_close(STREAM);
}
