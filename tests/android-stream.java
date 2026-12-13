package com.watertube.remote;

import java.io.*;
import java.net.InetAddress;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import javax.imageio.ImageIO;

import static com.watertube.remote.LanProtocol.*;

final class AndroidStreamChecks implements LanLink.Listener {
    static void check(boolean result) {
        if (!result) throw new AssertionError("WTL2 check failed");
    }
    private interface Step { void run() throws IOException; }
    private static void invalid(Step step) throws IOException {
        try { step.run(); }
        catch (IOException expected) { return; }
        throw new AssertionError("Accepted invalid WTL2 data");
    }
    private static DataInputStream stream(byte[]... parts) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        for (byte[] part : parts) bytes.write(part);
        return new DataInputStream(new ByteArrayInputStream(bytes.toByteArray()));
    }
    private static byte[] record(int seq, int top, int rows, byte[] data) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        out.write(message(seq, 9 + data.length));
        out.write(1);
        out.write(message((rows << 16) | top, -data.length));
        out.write(data);
        return out.toByteArray();
    }
    private static void parser() throws Exception {
        InetAddress local = InetAddress.getByName("192.168.54.231");
        check(sameSubnet(local, InetAddress.getByName("192.168.54.20"), 24));
        check(!sameSubnet(local, InetAddress.getByName("192.168.55.2"), 24));
        check(!sameSubnet(local, InetAddress.getByName("192.168.54.255"), 24));
        check(!sameSubnet(local, InetAddress.getByName("203.0.113.1"), 1));
        check(!isLocal(InetAddress.getByName("127.0.0.1")));
        invalid(() -> new Invite("WTL2-abc"));
        final int magic = 0x324c5457;
        invalid(() -> new LanProtocol(stream(message(magic, 4096, 4096, 7))));
        invalid(() -> new LanProtocol(stream(message(magic, 320, 180, 8))));
        byte[] rows = {1, 0, 64, 0, 17, 34, 51, 0, 0, 63, 0};
        LanProtocol good = new LanProtocol(stream(message(magic, 64, 64, 7)));
        check(good.next(stream(record(1, 0, 64, rows))) == VIDEO);
        int[] pixels = new int[4096];
        good.expand(good.patches[0], pixels);
        for (int pixel : pixels) check(pixel == 0xff332211);
        check(good.next(stream(message(2, BLANK))) == BLANK);
        invalid(() -> good.next(stream(record(3, 1, 63, rows))));
        for (int index : new int[]{0,2,7,9}) {
            byte[] bad = rows.clone();
            bad[index] = index == 0 ? (byte)0 : (byte)127;
            LanProtocol frame = new LanProtocol(stream(message(magic, 64, 64, 7)));
            frame.next(stream(record(1, 0, 64, bad)));
            invalid(() -> frame.expand(frame.patches[0], pixels));
        }
        LanProtocol restricted = new LanProtocol(stream(message(magic, 64, 64, 0)));
        LanProtocol runs = new LanProtocol(stream(message(magic, 64, 64, 7)));
        invalid(() -> runs.next(stream(message(0, FLAGS, 3))));
        check(runs.next(stream(message(0, FLAGS, 4))) == FLAGS && runs.flags == RUNS);
        invalid(() -> runs.next(stream(message(0, FLAGS, 5))));
        invalid(() -> restricted.next(stream(message(0, FLAGS, RUNS))));
        invalid(() -> restricted.next(stream(message(0, FLAGS, AUDIO))));
        invalid(() -> restricted.next(stream(message(0, PCM_BYTES), new byte[PCM_BYTES])));
        invalid(() -> restricted.next(stream(message(2, 0))));
        invalid(() -> restricted.next(stream(message(1, MAX_BYTES + 1))));
        invalid(() -> restricted.next(stream(record(1, 0, 64, rows))));
    }

    private final CountDownLatch revoked = new CountDownLatch(1);
    private boolean waiting, opened, played, keySent, blank, resumed, jpg, rle;
    private volatile Throwable failure;
    private LanLink link;
    private int[] pixels;
    private int grant;

    public void waiting() { waiting = true; }
    public void open(LanProtocol data) {
        check(waiting && data.flags == grant && data.width == 320 && data.height == 240);
        opened = true;
        pixels = new int[data.width * data.height];
    }
    public void audio(byte[] bytes) {
        check(opened && bytes.length == 1920 && bytes[0] == 77 && bytes[1919] == 99);
        played = true;
    }
    public void blank() {
        check(keySent);
        blank = true;
    }
    public void frame(LanProtocol data) throws IOException {
        check(opened);
        for (int i = 0; i < data.count; i++) {
            Patch p = data.patches[i];
            if (p.runs) {
                data.expand(p, pixels);
                check(pixels[p.y * data.width] == 0xfff03f19);
                rle = true;
            } else {
                java.awt.image.BufferedImage image = ImageIO.read(
                    new ByteArrayInputStream(data.payload, p.offset, p.size));
                check(image.getWidth() == data.width && image.getHeight() == p.rows);
                jpg = true;
            }
        }
        if (!keySent && jpg && rle && played) {
            link.input(KEY, 'W', 1); link.input(KEY, 'W', 0);
            link.input(ABS, 32768, 40960); link.input(REL, 10, -7);
            link.input(BUTTON, 1, 1); link.input(BUTTON, 1, 0);
            link.input(WHEEL, -120, 0);
            if ((grant & PAD) != 0) {
                link.gamepad(0x40801000, 0x80007fff, -1);
                link.gamepad(0xff000000, 0, 0);
                link.gamepad(0, 0, 0);
            }
            keySent = true;
        }
        if (blank && data.flags == grant) {
            if (resumed) { link.input(KEY, 'S', 1); link.input(KEY, 'S', 0); }
            resumed = true;
        }
    }
    public void flags(int flags) {
        check(resumed && flags == RUNS);
        revoked.countDown();
    }
    public void ended(String reason) {
        if (revoked.getCount() != 0) { failure = new AssertionError(reason); revoked.countDown(); }
    }

    private void run(String invite) throws Exception {
        grant = invite.startsWith("WTL3-") ? 15 : 7;
        Invite code = new Invite(invite);
        check(code.remote.isLoopbackAddress());
        link = new LanLink(code, this);
        Thread worker = new Thread(link);
        worker.setUncaughtExceptionHandler((t, ex) -> { failure = ex; revoked.countDown(); });
        worker.start();
        try {
            check(revoked.await(32, TimeUnit.SECONDS));
            if (failure != null) throw new AssertionError(failure);
            check(jpg && rle && played && resumed);
        } finally {
            link.close();
            worker.join(7000);
        }
        check(!worker.isAlive());
    }
    public static void main(String[] args) throws Exception {
        parser();
        new AndroidStreamChecks().run(new BufferedReader(new InputStreamReader(System.in)).readLine());
        System.out.println("[android-stream] WTL" + args[0] + " JVM and Windows TLS interop: certificate pin, JPEG, RLE, PCM, keyboard, mouse, pause, revoke and disconnect passed");
    }
}
