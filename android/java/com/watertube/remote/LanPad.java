package com.watertube.remote;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.util.SparseArray;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import java.util.HashSet;

import static com.watertube.remote.LanProtocol.*;

/** Touches, mouse and keyboard share a per-key hold count. The stick can hold
 * two directions while other fingers aim, shoot and jump independently. */
final class LanPad extends View {
    private static final int MOUSE = 256, STICK = -1, LOOK = -2, DIRECT = -3;
    private static final int[] BUTTONS = {MotionEvent.BUTTON_PRIMARY, MotionEvent.BUTTON_SECONDARY,
        MotionEvent.BUTTON_TERTIARY, MotionEvent.BUTTON_BACK, MotionEvent.BUTTON_FORWARD};
    private final int[] counts = new int[262];
    // Device and physical key identify a press. Left/right variants and
    // touchscreen modifiers share one Windows key and one reference count.
    private final HashSet<Long> hardware = new HashSet<>();
    private final SparseArray<Finger> fingers = new SparseArray<>();
    private final Paint brush = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF box = new RectF();
    private final LanLink link;
    private final Rect area;
    private float unit, cx, cy;
    private int mouseState;
    private boolean enabled, game = true;
    private final Runnable captureChanged;

    private static final class Finger {
        int kind, xKey, yKey;
        float x, y;
        Finger(int action, float left, float top) { kind = action; x = left; y = top; }
    }
    private static final class Key {
        final float x, y, width;
        final int code;
        final String label;
        Key(float x, float y, float width, int code, String label) {
            this.x = x; this.y = y; this.width = width; this.code = code; this.label = label;
        }
    }
    private static final Key[] PAD = {
        new Key(12, 191, 56, 16, "Shift"), new Key(74, 191, 48, 17, "Ctrl"),
        new Key(128, 191, 42, 27, "Esc"),
        new Key(-169, 191, 42, 'E', "E"), new Key(-121, 191, 42, 'R', "R"),
        new Key(-73, 191, 61, 9, "Tab"),
        new Key(-153, 134, 68, MOUSE+2, "右键"), new Key(-79, 134, 67, MOUSE+1, "左键"),
        new Key(-119, 72, 107, 32, "空格")
    };

    LanPad(Context context, LanLink link, Rect area, Typeface face, Runnable changed) {
        super(context);
        this.link = link;
        this.area = area;
        this.captureChanged = changed;
        brush.setTypeface(face);
        brush.setTextAlign(Paint.Align.CENTER);
        setFocusableInTouchMode(true);
        setContentDescription("游戏键鼠。左侧移动，中间滑动转向，右侧左右键和空格。");
    }
    void allow(boolean value) {
        if (enabled != value) { release(); enabled = value; invalidate(); }
    }
    void game(boolean value) {
        release();
        game = value; invalidate();
    }
    void release() {
        if (hasPointerCapture()) releasePointerCapture();
        if (enabled) link.input(RESET, 0, 0);
        java.util.Arrays.fill(counts, 0);
        fingers.clear();
        hardware.clear();
        mouseState = 0;
        invalidate();
    }

    private boolean blocked(int code) {
        return (counts[18] != 0 && (code == 9 || code == 115 || code == 32)) ||
            (counts[17] != 0 && (code == 27 || (counts[18] != 0 && code == 46)));
    }
    private void hold(int code, boolean down) {
        if (code <= 0) return;
        if (down) {
            if (++counts[code] != 1) return;
        } else if (counts[code] == 0 || --counts[code] != 0) return;
        if (code > MOUSE) link.input(BUTTON, code - MOUSE, down ? 1 : 0);
        else link.input(KEY, code, down ? 1 : 0);
        invalidate();
    }

    @Override protected void onSizeChanged(int w, int h, int ow, int oh) {
        release();
        unit = Math.min(getResources().getDisplayMetrics().density, Math.min(w / 356f, h / 200f));
        cx = 86 * unit; cy = h - 82 * unit;
    }

    private void bounds(Key key) {
        float x = (key.x < 0 ? getWidth() : 0) + unit * key.x;
        float y = getHeight() - key.y * unit;
        box.set(x, y, x + unit * key.width, y + unit * (key.y == 191 ? 41 : 54));
    }
    private void key(Canvas canvas, String label, int code, boolean round) {
        brush.setStyle(Paint.Style.FILL);
        brush.setColor(counts[code] > 0 ? 0xd32771e9 : 0x8c11233b);
        float radius = round ? box.width() / 2 : unit * 13;
        canvas.drawRoundRect(box, radius, radius, brush);
        brush.setColor(0x8fffffff); brush.setStyle(Paint.Style.STROKE); brush.setStrokeWidth(unit);
        canvas.drawRoundRect(box, radius, radius, brush);
        brush.setStyle(Paint.Style.FILL); brush.setColor(0xffffffff); brush.setTextSize(15 * unit);
        canvas.drawText(label, box.centerX(), box.centerY() - (brush.ascent() + brush.descent()) / 2, brush);
    }
    private void direction(Canvas c, int dx, int dy, char letter) {
        float x = cx + dx * 43 * unit, y = cy + dy * 43 * unit, r = 22 * unit;
        box.set(x-r, y-r, x+r, y+r);
        key(c, String.valueOf(letter), letter, true);
    }
    @Override protected void onDraw(Canvas canvas) {
        if (!enabled || !game) return;
        brush.setStyle(Paint.Style.FILL);
        brush.setColor(0x53152435);
        canvas.drawCircle(cx, cy, 69 * unit, brush);
        direction(canvas, 0, -1, 'W'); direction(canvas, -1, 0, 'A');
        direction(canvas, 0, 1, 'S'); direction(canvas, 1, 0, 'D');
        for (Key key : PAD) { bounds(key); key(canvas, key.label, key.code, false); }
    }
    private void stick(Finger f, float x, float y) {
        int horizontal = Math.abs(x-cx) < 15 * unit ? 0 : x < cx ? 'A' : 'D';
        int vertical = Math.abs(y-cy) < 15 * unit ? 0 : y < cy ? 'W' : 'S';
        if (horizontal != f.xKey) {
            hold(f.xKey, false); hold(horizontal, true); f.xKey = horizontal;
        }
        if (vertical != f.yKey) {
            hold(f.yKey, false); hold(vertical, true); f.yKey = vertical;
        }
    }
    private boolean absolute(float x, float y) {
        if (area.isEmpty() || !area.contains((int)x, (int)y)) return false;
        int px = Math.max(0, Math.min(65535, Math.round((x-area.left) * 65535 / Math.max(1, area.width()-1))));
        int py = Math.max(0, Math.min(65535, Math.round((y-area.top) * 65535 / Math.max(1, area.height()-1))));
        link.input(ABS, px, py);
        return true;
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        if (!enabled || !hasWindowFocus()) return false;
        if (event.isFromSource(InputDevice.SOURCE_MOUSE)) return mouse(event, false);
        int action = event.getActionMasked(), i = event.getActionIndex();
        if (action == MotionEvent.ACTION_CANCEL) { release(); return true; }
        if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_POINTER_DOWN) {
            float x = event.getX(i), y = event.getY(i);
            int kind = LOOK;
            if (game) {
                for (Key k : PAD) {
                    bounds(k);
                    if (box.contains(x, y)) { kind = k.code; break; }
                }
                if (kind == LOOK && Math.hypot(x-cx,y-cy) < 71*unit) kind = STICK;
            } else {
                if (fingers.size() != 0 || !absolute(x, y)) return true;
                kind = DIRECT;
            }
            if (blocked(kind)) return true;
            Finger f = new Finger(kind, x, y);
            fingers.put(event.getPointerId(i), f);
            if (kind == STICK) stick(f, x, y);
            else hold(kind == DIRECT ? MOUSE+1 : kind, true);
        } else if (action == MotionEvent.ACTION_MOVE) {
            for (int n = 0; n < event.getPointerCount(); n++) {
                Finger f = fingers.get(event.getPointerId(n));
                if (f == null) continue;
                float x = event.getX(n), y = event.getY(n);
                if (f.kind == STICK) stick(f, x, y);
                else if (f.kind == DIRECT) absolute(x, y);
                else if (f.kind == LOOK) {
                    int dx = Math.round((x - f.x) * 1.5f), dy = Math.round((y - f.y) * 1.5f);
                    link.input(REL, dx, dy);
                    f.x += dx / 1.5f; f.y += dy / 1.5f;
                }
            }
        } else if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP) {
            int id = event.getPointerId(i);
            Finger f = fingers.get(id);
            if (f != null) {
                hold(f.xKey, false); hold(f.yKey, false);
                hold(f.kind == DIRECT ? MOUSE+1 : f.kind, false);
                fingers.remove(id);
            }
        }
        return true;
    }

    @Override public void onPointerCaptureChange(boolean captured) {
        super.onPointerCaptureChange(captured);
        if (!captured) release();
        captureChanged.run();
    }
    @Override public boolean onCapturedPointerEvent(MotionEvent event) { return mouse(event, true); }
    @Override public boolean onGenericMotionEvent(MotionEvent event) {
        return event.isFromSource(InputDevice.SOURCE_MOUSE) && mouse(event, false);
    }
    private boolean mouse(MotionEvent event, boolean captured) {
        if (!enabled || !hasWindowFocus()) return false;
        if (event.getActionMasked() == MotionEvent.ACTION_CANCEL) { release(); return true; }
        boolean valid = true;
        if (captured) {
            if (event.getActionMasked() == MotionEvent.ACTION_MOVE ||
                event.getActionMasked() == MotionEvent.ACTION_HOVER_MOVE)
                link.input(REL, Math.round(event.getX()), Math.round(event.getY()));
        } else valid = absolute(event.getX(), event.getY());
        int state = valid ? event.getButtonState() : 0;
        for (int i=0; i<BUTTONS.length; i++) {
            int button = BUTTONS[i];
            if (((state ^ mouseState) & button) != 0) hold(MOUSE+1+i, (state & button) != 0);
        }
        mouseState = state;
        if (valid && event.getActionMasked() == MotionEvent.ACTION_SCROLL) {
            float clicks = event.getAxisValue(MotionEvent.AXIS_VSCROLL);
            int steps = Math.min(12, Math.max(1, Math.round(Math.abs(clicks))));
            if (clicks != 0) link.input(WHEEL, (clicks > 0 ? 120 : -120) * steps, 0);
        }
        return true;
    }

    boolean keyEvent(KeyEvent e) {
        if (!enabled || !hasWindowFocus()) return false;
        int vk = virtualKey(e.getKeyCode());
        if (vk == 0) return false;
        long physical = ((long)e.getDeviceId() << 32) | (e.getKeyCode() & 0xffffffffL);
        if (e.getAction() == KeyEvent.ACTION_UP) {
            if (hardware.remove(physical)) hold(vk, false);
        } else if (e.getAction() == KeyEvent.ACTION_DOWN && e.getRepeatCount() == 0) {
            if (blocked(vk) || e.isMetaPressed() || (e.isAltPressed() && (vk == 9 || vk == 115 || vk == 32)) ||
               (e.isCtrlPressed() && (vk == 27 || (e.isAltPressed() && vk == 46)))) return true;
            if (hardware.add(physical)) hold(vk, true);
        }
        return true;
    }
    private static int virtualKey(int k) {
        if (k >= KeyEvent.KEYCODE_A && k <= KeyEvent.KEYCODE_Z) return 'A'+k-KeyEvent.KEYCODE_A;
        if (k >= KeyEvent.KEYCODE_0 && k <= KeyEvent.KEYCODE_9) return '0'+k-KeyEvent.KEYCODE_0;
        if (k >= KeyEvent.KEYCODE_F1 && k <= KeyEvent.KEYCODE_F12) return 112+k-KeyEvent.KEYCODE_F1;
        if (k >= KeyEvent.KEYCODE_NUMPAD_0 && k <= KeyEvent.KEYCODE_NUMPAD_9) return 96+k-KeyEvent.KEYCODE_NUMPAD_0;
        switch (k) {
            case KeyEvent.KEYCODE_SHIFT_LEFT:
            case KeyEvent.KEYCODE_SHIFT_RIGHT: return 16;
            case KeyEvent.KEYCODE_CTRL_LEFT:
            case KeyEvent.KEYCODE_CTRL_RIGHT: return 17;
            case KeyEvent.KEYCODE_ALT_LEFT:
            case KeyEvent.KEYCODE_ALT_RIGHT: return 18;
            case KeyEvent.KEYCODE_SPACE: return 32;
            case KeyEvent.KEYCODE_TAB: return 9;
            case KeyEvent.KEYCODE_ESCAPE: return 27;
            case KeyEvent.KEYCODE_NUMPAD_ENTER:
            case KeyEvent.KEYCODE_ENTER: return 13;
            case KeyEvent.KEYCODE_DEL: return 8;
            case KeyEvent.KEYCODE_FORWARD_DEL: return 46;
            case KeyEvent.KEYCODE_INSERT: return 45;
            case KeyEvent.KEYCODE_DPAD_LEFT: return 37;
            case KeyEvent.KEYCODE_DPAD_UP: return 38;
            case KeyEvent.KEYCODE_DPAD_RIGHT: return 39;
            case KeyEvent.KEYCODE_DPAD_DOWN: return 40;
            case KeyEvent.KEYCODE_MOVE_HOME: return 36;
            case KeyEvent.KEYCODE_MOVE_END: return 35;
            case KeyEvent.KEYCODE_PAGE_UP: return 33;
            case KeyEvent.KEYCODE_PAGE_DOWN: return 34;
            case KeyEvent.KEYCODE_NUMPAD_DOT: return 110;
            case KeyEvent.KEYCODE_NUMPAD_ADD: return 107;
            case KeyEvent.KEYCODE_NUMPAD_SUBTRACT: return 109;
            case KeyEvent.KEYCODE_NUMPAD_MULTIPLY: return 106;
            case KeyEvent.KEYCODE_NUMPAD_DIVIDE: return 111;
            case KeyEvent.KEYCODE_GRAVE: return 192;
            case KeyEvent.KEYCODE_EQUALS: return 187;
            case KeyEvent.KEYCODE_MINUS: return 189;
            case KeyEvent.KEYCODE_LEFT_BRACKET: return 219;
            case KeyEvent.KEYCODE_RIGHT_BRACKET: return 221;
            case KeyEvent.KEYCODE_SEMICOLON: return 186;
            case KeyEvent.KEYCODE_APOSTROPHE: return 222;
            case KeyEvent.KEYCODE_COMMA: return 188;
            case KeyEvent.KEYCODE_PERIOD: return 190;
            case KeyEvent.KEYCODE_SLASH: return 191;
            case KeyEvent.KEYCODE_BACKSLASH: return 220;
            default: return 0;
        }
    }
}
