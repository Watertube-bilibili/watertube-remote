package com.watertube.remote;

import java.io.DataInputStream;
import java.io.IOException;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.SocketException;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.Base64;
import java.util.Enumeration;
import javax.net.ssl.X509TrustManager;

/** The Android receiver and the desktop interoperability checks share this parser. */
final class LanProtocol {
    static final int AUDIO = 1, INPUT = 2, RUNS = 4, PAD = 8, REQUEST = AUDIO | INPUT | RUNS;
    static final int PCM_BYTES = 1920, MAX_BYTES = 20 * 1024 * 1024;
    static final int KEY = 1, ABS = 2, REL = 3, BUTTON = 4, WHEEL = 5, RESET = 6;

    static final class Invite implements X509TrustManager {
        final InetAddress remote;
        final int port, capabilities;
        private final byte[] fingerprint, proof;

        Invite(String text) throws IOException {
            require(text != null && text.length() == 51 &&
                (text.startsWith("WTL2-") || text.startsWith("WTL3-")));
            capabilities = text.startsWith("WTL3-") ? REQUEST | PAD : REQUEST;
            byte[] data;
            try { data = Base64.getUrlDecoder().decode(text.substring(5)); }
            catch (IllegalArgumentException e) { throw new IOException("串流码无效"); }
            require(data.length == 34 && Base64.getUrlEncoder().withoutPadding()
                .encodeToString(data).equals(text.substring(5)));
            remote = InetAddress.getByAddress(Arrays.copyOf(data, 4));
            port = ((data[4] & 255) << 8) | (data[5] & 255);
            require(port >= 1024);
            fingerprint = Arrays.copyOfRange(data, 6, 22);
            proof = new byte[13];
            System.arraycopy(data, 22, proof, 0, 12);
            proof[12] = (byte)capabilities;
        }

        byte[] request() { return proof.clone(); }

        @Override public void checkServerTrusted(X509Certificate[] chain, String auth) throws CertificateException {
            if (chain == null || chain.length == 0) throw new CertificateException();
            try {
                byte[] hash = MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded());
                if (!MessageDigest.isEqual(fingerprint, Arrays.copyOf(hash, fingerprint.length)))
                    throw new CertificateException("串流码与本次证书不匹配");
            } catch (NoSuchAlgorithmException e) { throw new CertificateException(e); }
        }
        @Override public void checkClientTrusted(X509Certificate[] chain, String auth) throws CertificateException {
            throw new CertificateException();
        }
        @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }

        InetAddress bindAddress() throws SocketException {
            if (!isLocal(remote)) return null;
            Enumeration<NetworkInterface> adapters = NetworkInterface.getNetworkInterfaces();
            while (adapters != null && adapters.hasMoreElements()) {
                NetworkInterface adapter = adapters.nextElement();
                if (!adapter.isUp() || adapter.isLoopback()) continue;
                for (InterfaceAddress address : adapter.getInterfaceAddresses())
                    if (address != null && sameSubnet(address.getAddress(), remote, address.getNetworkPrefixLength()))
                        return address.getAddress();
            }
            return null;
        }
    }

    static boolean isLocal(InetAddress addr) {
        return addr instanceof Inet4Address && (addr.isSiteLocalAddress() || addr.isLinkLocalAddress());
    }

    static boolean sameSubnet(InetAddress local, InetAddress remote, int bits) {
        if (!isLocal(local) || !isLocal(remote) || bits < 1 || bits > 30 || local.equals(remote)) return false;
        int mask = -1 << (32 - bits);
        int a = Integer.reverseBytes(i32(local.getAddress(), 0));
        int b = Integer.reverseBytes(i32(remote.getAddress(), 0));
        return ((a ^ b) & mask) == 0 && (b & ~mask) != 0 && (b & ~mask) != ~mask;
    }

    static void require(boolean ok) throws IOException {
        if (!ok) throw new IOException("串流数据格式错误");
    }
    static int u16(byte[] b, int off) { return (b[off] & 255) | ((b[off+1] & 255) << 8); }
    static int i32(byte[] b, int off) { return u16(b, off) | (u16(b, off+2) << 16); }
    static int readInt(DataInputStream in) throws IOException { return Integer.reverseBytes(in.readInt()); }
    static byte[] message(int... fields) {
        byte[] bytes = new byte[fields.length * 4];
        int i = 0;
        for (int v : fields) {
            for (int n = 0; n < 4; n++) bytes[i++] = (byte)(v >>> (8 * n));
        }
        return bytes;
    }

    static final class Patch {
        int y, rows, offset, size;
        boolean runs;
    }

    final int width, height;
    int flags;
    int count;
    final Patch[] patches = new Patch[8];
    private boolean ready;
    private int sequence = 1;
    byte[] payload = new byte[256 * 1024];
    final byte[] audio = new byte[PCM_BYTES];
    static final int PCM = -3, FLAGS = -2, BLANK = -1, IDLE = 0, VIDEO = 1;

    LanProtocol(DataInputStream stream) throws IOException { this(stream, REQUEST); }
    LanProtocol(DataInputStream stream, int capabilities) throws IOException {
        require(readInt(stream) == 0x324c5457);
        width = readInt(stream);
        height = readInt(stream);
        flags = readInt(stream);
        require(width >= 64 && height >= 64 && width <= 5120 && height <= 4320 &&
            (long)width * height <= 4096 * 2160 && (flags & ~capabilities) == 0);
        for (int i = 0; i < patches.length; i++) patches[i] = new Patch();
    }

    int ack() { return sequence - 1; }
    int next(DataInputStream in) throws IOException {
        int seq = readInt(in), size = readInt(in);
        if (seq == 0) {
            if (size == FLAGS) {
                int value = readInt(in);
                require((value & ~flags) == 0 && (value & RUNS) == (flags & RUNS));
                flags = value;
                return FLAGS;
            }
            require(size == PCM_BYTES && (flags & AUDIO) != 0);
            in.readFully(audio);
            return PCM;
        }
        require(seq == sequence && size >= BLANK && size <= MAX_BYTES);
        sequence++;
        if (size == BLANK) { ready = false; return BLANK; }
        if (size == IDLE) return IDLE;
        if (payload.length < size) payload = new byte[Math.min(MAX_BYTES, size + 65536)];
        in.readFully(payload, 0, size);
        count = payload[0] & 255;
        require(count > 0 && count <= patches.length);
        int offset = 1, row = 0;
        for (int i = 0; i < count; i++) {
            Patch patch = patches[i];
            require(size - offset >= 8);
            patch.y = u16(payload, offset);
            patch.rows = u16(payload, offset + 2);
            int encoded = i32(payload, offset + 4);
            patch.offset = offset += 8;
            patch.runs = encoded < 0;
            patch.size = Math.abs(encoded);
            require(patch.y >= row && (ready || patch.y == row) && patch.rows > 0 &&
                    patch.y + patch.rows <= height && patch.size > 0 && patch.size <= size - offset);
            if (patch.runs) require((flags & RUNS) != 0);
            else checkJpeg(patch);
            row = patch.y + patch.rows;
            offset += patch.size;
        }
        require(offset == size && (ready || row == height));
        ready = true;
        return VIDEO;
    }

    // Match the single baseline JPEG emitted by the host. Check its dimensions
    // before asking the platform decoder to allocate pixel storage.
    private void checkJpeg(Patch patch) throws IOException {
        int at = patch.offset, end = at + patch.size;
        require(patch.size >= 16 && u16(payload, at) == 0xd8ff && u16(payload, end - 2) == 0xd9ff);
        boolean dimensions = false;
        at += 2;
        while (end - at >= 4) {
            require((payload[at] & 255) == 255);
            int marker = payload[at+1] & 255;
            int len = (payload[at+2] & 255) * 256 + (payload[at+3] & 255);
            require(len >= 2 && len <= end - at - 2);
            if (marker == 0xda) { require(dimensions); return; }
            if (marker == 0xc0) {
                require(!dimensions && len >= 11 && payload[at+4] == 8 &&
                    (payload[at+5] & 255) * 256 + (payload[at+6] & 255) == patch.rows &&
                    (payload[at+7] & 255) * 256 + (payload[at+8] & 255) == width);
                dimensions = true;
            } else require(marker == 0xdb || marker == 0xc4 || marker == 0xdd ||
                           (marker >= 0xe0 && marker <= 0xef));
            at += len + 2;
        }
        throw new IOException("缺少有效的图像数据");
    }

    // Each worker owns disjoint rows of a single reusable pixel array.
    void expand(Patch p, int[] pixels) throws IOException {
        int pos = p.offset, end = pos + p.size, top = p.y * width;
        int out = top, last = top + p.rows * width;
        while (out < last) {
            require(end - pos >= 2);
            int n = u16(payload, pos);
            pos += 2;
            if (n == 0) {
                require(out > top && end - pos >= 2);
                int repeat = u16(payload, pos);
                pos += 2;
                require(repeat > 0 && repeat <= (last-out) / width);
                for (int r = 0; r < repeat; r++, out += width)
                    System.arraycopy(pixels, out-width, pixels, out, width);
            } else {
                require(n <= width && n <= (end-pos) / 5);
                int rowEnd = out + width;
                for (int i = 0; i < n; i++) {
                    int span = u16(payload, pos);
                    require(span > 0 && span <= rowEnd - out);
                    int color = 0xff000000 | u16(payload, pos+2) | ((payload[pos+4] & 255) << 16);
                    Arrays.fill(pixels, out, out+span, color);
                    out += span;
                    pos += 5;
                }
                require(out == rowEnd);
            }
        }
        require(pos == end);
    }
}
