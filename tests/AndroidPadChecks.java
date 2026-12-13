package com.watertube.remote;

import java.io.ByteArrayInputStream;
import java.io.DataInputStream;
import java.io.IOException;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.ArrayDeque;
import java.util.Base64;

import static com.watertube.remote.LanController.*;
import static com.watertube.remote.LanProtocol.*;

final class AndroidPadChecks {
    private static void check(boolean ok) { if (!ok) throw new AssertionError("Gamepad regression"); }

    private static void driving() {
        LanController screen = new LanController(), physical = new LanController();
        int previous = -1;
        for (int i = 0; i <= 255; i++) {
            screen.touch(RT, 0, 39 - i * 78f / 255, false);
            int gas = screen.report(physical, DEFAULT) >>> 24;
            check(gas > previous && gas == i);
            previous = gas;
        }
        screen.touch(RT, 0, 0, false);
        screen.touch(LT, 0, -99, false);
        screen.touch(LEFT, -40, -40, false);
        screen.touch(CROSS, 40, 40, false);
        screen.touch(12, 0, 0, false);
        check(screen.report(physical, DEFAULT) == 0x80ff100a && screen.left == 0x7fff8000);
        screen.touch(LT, 0, 50, false);
        check(screen.report(physical, DEFAULT) == 0x8000100a);
        screen.clear();
        screen.touch(RT, 0, 54, true);
        check(screen.report(physical, DEFAULT) == 0xff000000);
        screen.clear();
        check(screen.report(physical, DEFAULT) == 0 && screen.left == 0 && screen.right == 0);
        check(stick(2, 2) == 0x80007fff && stick(0, 0) == 0);
        physical.lt = 63; physical.rt = 198; physical.hat = 9;
        check(screen.report(physical, swap(DEFAULT, LT, RT)) == 0x3fc60009);
        screen.touch(RT, 0, -60, false);
        check(screen.report(physical, DEFAULT) == 0xff3f0009);
        screen.clear(); physical.clear();
        for (int from = 0; from < 16; from++) for (int to = 0; to < 16; to++) {
            physical.buttons = 1 << from;
            String map = swap(DEFAULT, from, to);
            check(mapping(map).equals(map) && swap(map, from, from).equals(DEFAULT));
            check(screen.report(physical, map) == (to == LT ? 0x00ff0000 : to == RT ? 0xff000000 : 1 << to));
        }
        int all = 0;
        for (int i = 1; i <= 16; i++) all |= 1 << numberedButton(i);
        check(all == 65535 && numberedButton(1) == 12 && numberedButton(8) == RT);
        screen.touch(RT, 0, 0, false);
        physical.clear();
        check(screen.report(physical, DEFAULT) == 0x80000000);
        check(mapping("0000000000000000").equals(DEFAULT));
    }
    private static DataInputStream header(int flags) {
        return new DataInputStream(new ByteArrayInputStream(message(0x324c5457, 320, 180, flags)));
    }
    @SuppressWarnings("unchecked")
    private static void queue() throws Exception {
        byte[] bytes = new byte[34];
        bytes[4] = 4;
        String token = Base64.getUrlEncoder().withoutPadding().encodeToString(bytes);
        Invite legacy = new Invite("WTL2-" + token), game = new Invite("WTL3-" + token);
        check(legacy.request()[12] == 7 && game.request()[12] == 15);
        try { new LanProtocol(header(PAD), legacy.capabilities); throw new AssertionError(); }
        catch (IOException expected) { /* A WTL2 sender cannot grant pad access. */ }
        check(new LanProtocol(header(PAD), game.capabilities).flags == PAD);
        LanLink link = new LanLink(game, null);
        Method permit = LanLink.class.getDeclaredMethod("permit", int.class);
        permit.setAccessible(true);
        Field field = LanLink.class.getDeclaredField("outgoing");
        field.setAccessible(true);
        ArrayDeque<byte[]> queue = (ArrayDeque<byte[]>)field.get(link);
        link.gamepad(1, 0, 0);
        check(queue.isEmpty());
        permit.invoke(link, PAD);
        link.input(KEY, 'A', 1);
        link.gamepad(0xff000000, 0, 0);
        link.gamepad(0xff000000, 127, -128);
        link.gamepad(0, 0, 0);
        check(queue.size() == 2);
        byte[] press = queue.remove();
        check(i32(press, 0) == -3 && (press[7] & 255) == 255 && i32(press, 8) == 127 && i32(press, 12) == -128);
        check(i32(queue.remove(), 4) == 0);
        permit.invoke(link, PAD | INPUT);
        link.gamepad(REL, 0, 0);
        link.input(REL, 4, 5);
        check(queue.size() == 2);
        link.input(RESET, 0, 0);
        check(queue.size() == 2 && i32(queue.getFirst(), 0) == -3);
        link.gamepad(0x40000000, 0, 0);
        link.gamepad(0x80000000, 0, 0);
        link.gamepad(0xff000000, 0, 0);
        link.replaceGamepad(0, 0, 0);
        check(queue.size() == 2 && i32(queue.getFirst(), 0) == -2);
        check(i32(queue.getLast(), 0) == -3 && i32(queue.getLast(), 4) == 0);
        link.replaceGamepad(0x80000000, 0, 0);
        check(queue.size() == 2 && i32(queue.getLast(), 4) == 0x80000000);
        permit.invoke(link, INPUT);
        link.gamepad(1, 0, 0);
        check(queue.size() == 1 && i32(queue.getFirst(), 0) == -2);
        permit.invoke(link, 0);
        check(queue.isEmpty());
    }
    public static void main(String[] args) throws Exception {
        driving(); queue();
        System.out.println("[android-pad] 256 pressures, instant, combined input, 256 mappings, grants and queue passed");
    }
}
