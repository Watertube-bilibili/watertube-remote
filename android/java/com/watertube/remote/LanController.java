package com.watertube.remote;

/** One Xbox layout. Positions 10 and 11 represent analog triggers locally
 * and are reserved in the wire button mask. */
final class LanController {
    static final int LT = 10, RT = 11, LEFT = 16, RIGHT = 17, CROSS = 18;
    static final String[] NAMES = {"上", "下", "左", "右", "Start", "Back", "L3", "R3",
        "LB", "RB", "LT", "RT", "A", "B", "X", "Y"};
    static final String DEFAULT = "0123456789abcdef";
    // Numbered buttons on generic USB pads have no standard labels.
    static int numberedButton(int number) {
        return DEFAULT.indexOf("cdef89ab54670123".charAt(number - 1));
    }
    int buttons, hat, lt, rt, left, right;

    void clear() { buttons = hat = lt = rt = left = right = 0; }

    static String mapping(String saved) {
        if (saved.length() == DEFAULT.length()) {
            for (int i = 0; i < DEFAULT.length(); i++)
                if (saved.indexOf(DEFAULT.charAt(i)) < 0) return DEFAULT;
            return saved;
        }
        return DEFAULT;
    }
    static String swap(String map, int source, int target) {
        char[] outputs = map.toCharArray();
        int other = map.indexOf(DEFAULT.charAt(target));
        outputs[other] = map.charAt(source);
        outputs[source] = DEFAULT.charAt(target);
        return new String(outputs);
    }
    static int trigger(float travel, boolean instant) {
        return instant ? 255 : Math.max(0, Math.min(255, Math.round(travel * 255)));
    }
    static int directions(float x, float y) {
        return (x < -.45f ? 4 : x > .45f ? 8 : 0) | (y < -.45f ? 1 : y > .45f ? 2 : 0);
    }
    private static int axis(float value) {
        return Math.max(-32768, Math.min(32767, Math.round(value * 32768)));
    }
    static int stick(float x, float y) {
        return (axis(x) & 65535) | (axis(-y) << 16);
    }

    // x and y are relative to each control's center, positive y points down.
    void touch(int key, float x, float y, boolean instant) {
        switch (key) {
            case LT: lt = trigger(.5f-y/78, instant); break;
            case RT: rt = trigger(.5f-y/78, instant); break;
            case LEFT: left = stick(x/40, y/40); break;
            case RIGHT: right = stick(x/40, y/40); break;
            case CROSS: buttons |= directions(x/40, y/40); break;
            default: buttons |= 1 << key;
        }
    }

    // Physical remapping never changes the labels or semantics of touch controls.
    int report(LanController physical, String map) {
        int bits = buttons, brake = lt, gas = rt;
        for (int i = 0; i < 16; i++) {
            int value = ((physical.buttons | physical.hat) & (1 << i)) != 0 ? 255 :
                i == LT ? physical.lt : i == RT ? physical.rt : 0;
            if (value == 0) continue;
            int target = DEFAULT.indexOf(map.charAt(i));
            if (target == LT) brake = Math.max(brake, value);
            else if (target == RT) gas = Math.max(gas, value);
            else if (value >= 128) bits |= 1 << target;
        }
        return (bits & 0xf3ff) | (brake << 16) | (gas << 24);
    }
}
