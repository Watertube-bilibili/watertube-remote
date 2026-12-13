package com.watertube.remote;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.os.Process;

/** Dedicated playback thread and six packets of storage. No microphone access. */
final class LanSound implements Runnable {
    private final byte[][] ring = new byte[6][LanProtocol.PCM_BYTES];
    private int head, size;
    private boolean flush, stop, muted, started;
    private final Runnable unavailable;

    LanSound(Runnable error) { unavailable = error; }

    synchronized void submit(byte[] pcm) {
        if (muted || stop) return;
        if (!started) {
            started = true;
            new Thread(this, "WaterTube game sound").start();
        }
        if (size == ring.length) {
            head = (head + 1) % ring.length;
            size--;
        }
        System.arraycopy(pcm, 0, ring[(head + size++) % ring.length], 0, pcm.length);
        notifyAll();
    }
    synchronized void mute(boolean value) { muted = value; if (value) clear(); }
    synchronized void clear() { size = 0; flush = true; notifyAll(); }
    synchronized void close() { stop = true; clear(); }

    @Override public void run() {
        AudioTrack track = null;
        try {
            Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO);
            int channel = AudioFormat.CHANNEL_OUT_STEREO, format = AudioFormat.ENCODING_PCM_16BIT;
            int minimum = AudioTrack.getMinBufferSize(48000, channel, format);
            if (minimum <= 0) throw new IllegalStateException();
            track = new AudioTrack.Builder()
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_GAME)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(48000)
                    .setEncoding(format).setChannelMask(channel).build())
                .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
                .setTransferMode(AudioTrack.MODE_STREAM)
                .setBufferSizeInBytes(Math.max(minimum, LanProtocol.PCM_BYTES * 3)).build();
            if (track.getState() != AudioTrack.STATE_INITIALIZED) throw new IllegalStateException();
            byte[] packet = new byte[LanProtocol.PCM_BYTES];
            while (true) {
                boolean reset;
                synchronized (this) {
                    while (!stop && !flush && size == 0) wait();
                    if (stop) break;
                    reset = flush;
                    flush = false;
                    if (!reset) {
                        System.arraycopy(ring[head], 0, packet, 0, packet.length);
                        head = (head + 1) % ring.length;
                        size--;
                    }
                }
                if (reset) {
                    if (track.getPlayState() == AudioTrack.PLAYSTATE_PLAYING) track.pause();
                    track.flush();
                    continue;
                }
                if (track.getPlayState() != AudioTrack.PLAYSTATE_PLAYING) track.play();
                int offset = 0;
                while (offset < packet.length) {
                    int count = track.write(packet, offset, packet.length-offset, AudioTrack.WRITE_BLOCKING);
                    if (count <= 0) throw new IllegalStateException();
                    offset += count;
                }
            }
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        } catch (RuntimeException e) {
            close();
            unavailable.run();
        } finally {
            if (track != null) track.release();
        }
    }
}
