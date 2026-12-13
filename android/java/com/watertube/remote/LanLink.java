package com.watertube.remote;

import java.io.BufferedInputStream;
import java.io.DataInputStream;
import java.io.EOFException;
import java.io.IOException;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.security.GeneralSecurityException;
import java.util.Iterator;
import java.util.ArrayDeque;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLException;
import javax.net.ssl.SSLSocket;
import javax.net.ssl.TrustManager;

import static com.watertube.remote.LanProtocol.*;

/** All UI input and frame receipts share one ordered, bounded TLS writer. */
final class LanLink implements Runnable {
    interface Listener {
        void waiting();
        void open(LanProtocol video) throws IOException;
        void frame(LanProtocol video) throws IOException;
        default void ready() {}
        void audio(byte[] bytes);
        void flags(int permissions);
        void blank();
        void ended(String text);
    }

    private final Listener listener;
    private final Invite invite;
    private final Socket socket = new Socket();
    private final ArrayDeque<byte[]> outgoing = new ArrayDeque<>();
    private volatile boolean closing, failed;
    private int control;
    private Thread writer;
    private static final int MAX_QUEUED = 128;

    LanLink(Invite invite, Listener listener) {
        this.listener = listener;
        this.invite = invite;
    }

    private synchronized void permit(int flags) {
        if ((control & ~flags & INPUT) != 0) discard(-2);
        if ((control & ~flags & PAD) != 0) discard(-3);
        control = flags;
    }
    private void discard(int tag) {
        for (Iterator<byte[]> it = outgoing.iterator(); it.hasNext();)
            if (i32(it.next(), 0) == tag) it.remove();
    }
    synchronized void input(int op, int a, int b) {
        if ((control & INPUT) == 0 || closing || failed) return;
        if (op == RESET) discard(-2);
        if (op == REL || op == ABS) {
            byte[] tail = outgoing.peekLast();
            if (tail != null && i32(tail, 0) == -2 && i32(tail, 4) == op) {
                if (op == REL) { a += i32(tail, 8); b += i32(tail, 12); }
                outgoing.removeLast();
            }
            if (op == REL) {
                a = Math.max(-4096, Math.min(4096, a)); b = Math.max(-4096, Math.min(4096, b));
                if (a == 0 && b == 0) return;
            }
        }
        enqueue(message(-2, op, a, b));
    }
    synchronized void gamepad(int buttonsAndTriggers, int left, int right) {
        if ((control & PAD) == 0 || closing || failed) return;
        byte[] tail = outgoing.peekLast();
        // Merge only repeated button and trigger states. Even a quick tap
        // must reach the host before its release.
        if (tail != null && i32(tail, 0) == -3 && i32(tail, 4) == buttonsAndTriggers)
            outgoing.removeLast();
        enqueue(message(-3, buttonsAndTriggers, left, right));
    }
    synchronized void replaceGamepad(int state, int left, int right) {
        discard(-3);
        gamepad(state, left, right);
    }
    private void enqueue(byte[] packet) {
        if (outgoing.size() >= MAX_QUEUED) {
            discard(-2); discard(-3);
            if ((control & INPUT) != 0) outgoing.addLast(message(-2, RESET, 0, 0));
            if ((control & PAD) != 0) outgoing.addLast(message(-3, 0, 0, 0));
        } else outgoing.addLast(packet);
        notifyAll();
    }
    private synchronized void ack(int sequence) throws IOException {
        if (closing) return;
        if (outgoing.size() > MAX_QUEUED + 4) throw new IOException("发送队列已满");
        outgoing.addLast(message(sequence));
        notifyAll();
    }
    private void pump(OutputStream out) {
        try {
            while (true) {
                byte[] next;
                synchronized (this) {
                    while (!closing && outgoing.isEmpty()) wait();
                    if (outgoing.isEmpty()) return;
                    next = outgoing.removeFirst();
                }
                out.write(next);
            }
        } catch (Exception end) {
            failed = true;
            abort();
        }
    }

    private void abort() {
        try { socket.close(); } catch (IOException ignored) {}
    }

    synchronized void close() {
        if (closing) return;
        input(RESET, 0, 0);
        replaceGamepad(0, 0, 0);
        closing = true;
        notifyAll();
        final Thread draining = writer;
        new Thread(() -> {
            if (draining != null) {
                try { draining.join(80); }
                catch (InterruptedException e) { Thread.currentThread().interrupt(); }
            }
            abort();
        }, "WaterTube LAN close").start();
    }

    @Override public void run() {
        String result = "本次串流已断开";
        try {
            InetAddress local = invite.bindAddress();
            if (local == null) {
                result = "请连接与电脑相同的 IPv4 局域网，并检查电脑选择的网卡。";
                return;
            }
            if (closing) return;
            socket.bind(new InetSocketAddress(local, 0));
            socket.setTcpNoDelay(true);
            socket.connect(new InetSocketAddress(invite.remote, invite.port), 5000);
            SSLContext context = SSLContext.getInstance("TLSv1.2");
            context.init(null, new TrustManager[]{invite}, null);
            // Only this socket trusts the invitation fingerprint. The WebView
            // and the platform-wide trust store remain unchanged.
            try (SSLSocket tls = (SSLSocket)context.getSocketFactory().createSocket(
                    socket, invite.remote.getHostAddress(), invite.port, true)) {
                tls.setEnabledProtocols(new String[]{"TLSv1.2"});
                tls.setSoTimeout(6000);
                tls.startHandshake();
                if (closing) return;
                OutputStream out = tls.getOutputStream();
                DataInputStream in = new DataInputStream(new BufferedInputStream(tls.getInputStream(), 32768));
                out.write(invite.request());
                tls.setSoTimeout(37000);
                listener.waiting();
                int answer = in.read();
                if (answer == 0) { result = "电脑端拒绝了本次串流。"; return; }
                if (answer != 1 || closing) return;
                tls.setSoTimeout(12000);
                receive(in, out);
            }
        } catch (SSLException | GeneralSecurityException e) {
            result = "无法验证发送端身份，请重新生成串流码。";
        } catch (SocketTimeoutException timeout) {
            result = "连接超时，请检查局域网和电脑上的确认提示。";
        } catch (EOFException disconnected) {
            result = "电脑端已断开串流。";
        } catch (OutOfMemoryError memory) {
            result = "可用内存不足，请将电脑端分辨率调低后重试。";
        } catch (IOException | RuntimeException e) {
            result = "连接中断，请核对同一局域网与串流码后重试。";
        } finally {
            synchronized (this) { closing = true; outgoing.clear(); notifyAll(); }
            abort();
            listener.ended(result);
        }
    }

    private void receive(DataInputStream in, OutputStream out) throws IOException {
        LanProtocol stream = new LanProtocol(in, invite.capabilities);
        listener.open(stream);
        synchronized (this) {
            if (closing) return;
            writer = new Thread(() -> pump(out), "WaterTube LAN input");
            writer.start();
        }
        boolean shown = false;
        while (!closing && !failed) {
            int type = stream.next(in);
            if (closing) break;
            if (type == PCM) {
                if (shown) listener.audio(stream.audio);
                continue;
            }
            if (type == FLAGS) {
                permit(shown ? stream.flags : 0);
                listener.flags(stream.flags);
                continue;
            }
            if (type == BLANK) {
                shown = false;
                permit(0);
                listener.blank();
            } else if (type == VIDEO) {
                listener.frame(stream);
            }
            ack(stream.ack());
            if (type == VIDEO && !shown) {
                shown = true;
                permit(stream.flags);
                listener.ready();
            }
        }
    }
}
