package design.dotterel.firstdraft.pocket;

import android.annotation.SuppressLint;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.media.audiofx.AutomaticGainControl;
import android.media.audiofx.AcousticEchoCanceler;

import java.io.File;
import java.io.FileOutputStream;
import java.io.RandomAccessFile;
import java.util.ArrayDeque;

final class AudioCapture {
    interface Failure { void failed(String message); }
    static final int RATE = 48_000;
    private final Object gate = new Object();
    private final ArrayDeque<byte[]> preRoll = new ArrayDeque<>();
    private final Failure failure;
    private AudioRecord recorder;
    private AutomaticGainControl automaticGain;
    private AcousticEchoCanceler echoCanceler;
    private Thread thread;
    private volatile boolean running;
    private volatile double peak,rms;
    private boolean capturing;
    private long totalFrames,firstFrame;
    volatile long micOrigin;
    long firstSampleNs(){return micOrigin==0?0:micOrigin+firstFrame*1000000000L/RATE;}
    private FileOutputStream output;
    private File activeFile;
    private int preRollBytes;
    private String mode="speaker_clean";
    private boolean aecAvailable,aecEnabled;
    private int audioSource=MediaRecorder.AudioSource.MIC;

    AudioCapture(Failure failure) { this.failure = failure; }

    void arm(String requestedMode,android.media.AudioManager devices,boolean bluetooth) throws Exception {
        if (running) return;
        mode=validMode(requestedMode);aecAvailable=AcousticEchoCanceler.isAvailable();
        int minimum = AudioRecord.getMinBufferSize(RATE, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        int buffer = Math.max(minimum * 2, 16 * 1024);
        // Voice-call processing can remove sustained singing before it reaches the
        // WAV (observed on Galaxy S21 FE). Speaker Clean must preserve the same
        // microphone capture as Headphones; reversible cleanup runs on desktop.
        int preferred=mode.equals("raw")?MediaRecorder.AudioSource.UNPROCESSED:MediaRecorder.AudioSource.MIC;
        try { recorder = create(preferred, buffer);audioSource=preferred; } catch(Exception ignored) { recorder = null; }
        if (recorder == null || recorder.getState() != AudioRecord.STATE_INITIALIZED) { if(recorder!=null)recorder.release(); recorder = create(MediaRecorder.AudioSource.MIC, buffer);audioSource=MediaRecorder.AudioSource.MIC; }
        if (recorder.getState() != AudioRecord.STATE_INITIALIZED) { recorder.release(); throw new Exception("This phone could not open a 48 kHz microphone session."); }
        // Bluetooth media stays on A2DP/LE. Never request call mode, SCO, or
        // audio focus that would duck the instrumental when the mic opens.
        if(bluetooth)try{
            for(android.media.AudioDeviceInfo d:devices.getDevices(android.media.AudioManager.GET_DEVICES_INPUTS)){
                if(d.getType()==android.media.AudioDeviceInfo.TYPE_BUILTIN_MIC&&recorder.setPreferredDevice(d))break;
            }
        }catch(SecurityException|IllegalArgumentException ignored){
            // Some vendors choose the input themselves. Keep the media stream.
        }
        aecEnabled=false;
        // Preserve vocal dynamics. AGC can pump the leaked beat up between words and
        // makes reference cancellation substantially less stable.
        if(AutomaticGainControl.isAvailable())try{automaticGain=AutomaticGainControl.create(recorder.getAudioSessionId());if(automaticGain!=null)automaticGain.setEnabled(false);}catch(Exception ignored){automaticGain=null;}
        totalFrames=micOrigin=0; recorder.startRecording();
        if(recorder.getRecordingState()!=AudioRecord.RECORDSTATE_RECORDING)throw new java.io.IOException("Microphone is busy.");
        running = true;
        thread = new Thread(() -> captureLoop(960), "FirstDraftPocketMic"); thread.setPriority(Thread.MAX_PRIORITY); thread.start();
    }

    @SuppressLint("MissingPermission")
    private AudioRecord create(int source, int size) {
        return new AudioRecord.Builder()
                .setAudioSource(source)
                .setAudioFormat(new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(RATE).setChannelMask(AudioFormat.CHANNEL_IN_MONO).build())
                .setBufferSizeInBytes(size).build();
    }

    private void captureLoop(int blockSize) {
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO);
        android.media.AudioTimestamp stamp=new android.media.AudioTimestamp();
        byte[] buffer = new byte[blockSize];
        try {
            int stalled=0;
            long checkAt=RATE*5;
            while (running) {
                int count = recorder.read(buffer, 0, buffer.length, AudioRecord.READ_BLOCKING);
                if (!running) break;
                if (count<0||count==0&&++stalled>100)throw new java.io.IOException("Microphone input was interrupted.");
                if (count==0)continue;
                stalled=0;
                if(recorder.getTimestamp(stamp,android.media.AudioTimestamp.TIMEBASE_MONOTONIC)==AudioRecord.SUCCESS&&stamp.framePosition>0)
                    micOrigin=stamp.nanoTime-stamp.framePosition*1000000000L/RATE;
                double[] level=AudioInputLevel.measure(buffer,count);peak=level[0];rms=level[1];
                synchronized (gate) {
                    totalFrames+=count/2;
                    if (capturing && output != null) {
                        output.write(buffer,0,count);
                        if(totalFrames>=checkAt){
                            checkAt=totalFrames+RATE*5;
                            long size=(totalFrames-firstFrame)*2;
                            if(size>2_000_000_000L)throw new java.io.IOException("Recording reached the file size limit.");
                            if(activeFile.getUsableSpace()<size+12_000_000L)
                                throw new java.io.IOException("Low storage. Free space before recording again.");
                        }
                    }
                    else {
                        byte[] block=java.util.Arrays.copyOf(buffer,count);
                        preRoll.addLast(block); preRollBytes += block.length;
                        int maximum = RATE * 2 / 4;
                        while (preRollBytes > maximum && !preRoll.isEmpty()) preRollBytes -= preRoll.removeFirst().length;
                    }
                }
            }
        } catch (Exception error) { if (running) failure.failed(error.getMessage() == null ? "Microphone capture stopped." : error.getMessage()); }
    }

    double startTake(File file) throws Exception {
        return startTake(file,true);
    }
    double startTake(File file,boolean includePreRoll) throws Exception {
        if(file.getParentFile().getUsableSpace()<16_000_000)throw new Exception("Free at least 16 MB before recording so your original can be saved safely.");
        synchronized (gate) {
            if (capturing) throw new Exception("A take is already recording.");
            activeFile = file; output = new FileOutputStream(file, false); output.write(new byte[44]);
            double preRollSeconds=includePreRoll?preRollBytes/(double)(RATE*2):0;
            firstFrame=totalFrames-(includePreRoll?preRollBytes/2:0);
            if(includePreRoll)for (byte[] block : preRoll) output.write(block);
            preRoll.clear(); preRollBytes = 0; capturing = true;
            return preRollSeconds;
        }
    }

    File stopTake() throws Exception {
        File file;
        synchronized (gate) {
            if (!capturing || output == null || activeFile == null) return null;
            capturing = false; output.flush(); output.getFD().sync(); output.close(); output = null; file = activeFile; activeFile = null;
        }
        repairWav(file); return file;
    }

    boolean isCapturing() { synchronized (gate) { return capturing; } }
    long frames(){synchronized(gate){return capturing?totalFrames-firstFrame:0;}}
    double peak(){return peak;} double rms(){return rms;}
    String mode(){return mode;} boolean aecAvailable(){return aecAvailable;} boolean aecEnabled(){return aecEnabled;} int audioSource(){return audioSource;}


    void release() {
        running = false;
        try { if (recorder != null) recorder.stop(); } catch (Exception ignored) {}
        try { if (thread != null) thread.join(1000); } catch (InterruptedException ignored) { Thread.currentThread().interrupt(); }
        synchronized (gate) { try { if (output != null) output.close(); } catch (Exception ignored) {} output = null; capturing = false;preRoll.clear();preRollBytes=0;peak=rms=0; }
        if(automaticGain!=null)automaticGain.release();automaticGain=null;if(echoCanceler!=null)echoCanceler.release();echoCanceler=null;aecEnabled=false;if (recorder != null) recorder.release(); recorder = null;
    }

    private static String validMode(String value){return "headphones".equals(value)||"raw".equals(value)?value:"speaker_clean";}

    static void repairWav(File file) throws Exception {
        if (!file.isFile() || file.length() < 44) return;
        long pcm = file.length() - 44;
        try (RandomAccessFile wav = new RandomAccessFile(file, "rw")) {
            wav.seek(0); wav.writeBytes("RIFF"); little32(wav, 36 + pcm); wav.writeBytes("WAVEfmt "); little32(wav, 16); little16(wav, 1); little16(wav, 1);
            little32(wav, RATE); little32(wav, RATE * 2); little16(wav, 2); little16(wav, 16); wav.writeBytes("data"); little32(wav, pcm);
        }
    }

    private static void little16(RandomAccessFile file, long value) throws Exception { file.write((int)value & 255); file.write((int)(value >> 8) & 255); }
    private static void little32(RandomAccessFile file, long value) throws Exception { file.write((int)value & 255); file.write((int)(value >> 8) & 255); file.write((int)(value >> 16) & 255); file.write((int)(value >> 24) & 255); }
}
