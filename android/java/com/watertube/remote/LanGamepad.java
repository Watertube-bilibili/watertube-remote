package com.watertube.remote;

import android.app.AlertDialog;
import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.util.SparseIntArray;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.widget.Toast;

import static android.view.KeyEvent.*;
import static android.view.MotionEvent.*;
import static com.watertube.remote.LanController.*;

/** Touch and one connected gamepad share a single host controller. UI thread only. */
final class LanGamepad extends View implements Runnable {
    private static final int[] KEYS = {KEYCODE_DPAD_UP, KEYCODE_DPAD_DOWN, KEYCODE_DPAD_LEFT,
        KEYCODE_DPAD_RIGHT, KEYCODE_BUTTON_START, KEYCODE_BUTTON_SELECT, KEYCODE_BUTTON_THUMBL,
        KEYCODE_BUTTON_THUMBR, KEYCODE_BUTTON_L1, KEYCODE_BUTTON_R1, KEYCODE_BUTTON_L2,
        KEYCODE_BUTTON_R2, KEYCODE_BUTTON_A, KEYCODE_BUTTON_B, KEYCODE_BUTTON_X, KEYCODE_BUTTON_Y};
    private final LanController touch = new LanController(), hardware = new LanController();
    private final SparseIntArray fingers = new SparseIntArray();
    private final RectF[] areas = new RectF[CROSS + 1];
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final SharedPreferences prefs;
    private final LanLink link;
    private boolean allowed, instant, external;
    private String map;
    private float scale;
    private int device = -1, buttons, left, right;
    private AlertDialog dialog;
    boolean overlay;

    LanGamepad(Context context, LanLink link, Typeface font) {
        super(context);
        this.link = link;
        prefs = context.getSharedPreferences("stream-gamepad", Context.MODE_PRIVATE);
        overlay = prefs.getBoolean("overlay", true);
        instant = prefs.getBoolean("instant", false);
        external = prefs.getBoolean("external", true);
        map = mapping(prefs.getString("map", DEFAULT));
        paint.setTypeface(font);
        paint.setTextAlign(Paint.Align.CENTER);
        for (int i = 0; i < areas.length; i++) areas[i] = new RectF();
        setContentDescription("屏幕手柄，左侧 LT 刹车，右侧 RT 油门。点工具栏手柄切换扳机模式。");
    }

    void allow(boolean active) {
        if (active == allowed) return;
        if (!active) release();
        allowed = active;
        invalidate();
    }
    void release() {
        fingers.clear(); touch.clear(); hardware.clear(); device = -1;
        publish(true);
    }
    void removed(int id) {
        if (device != id) return;
        hardware.clear(); device = -1;
        publish(true);
    }

    private void publish() { publish(false); }
    private void publish(boolean replace) {
        int state = touch.report(hardware, map);
        int l = touch.left != 0 ? touch.left : hardware.left;
        int r = touch.right != 0 ? touch.right : hardware.right;
        if (!replace && buttons == state && left == l && right == r) return;
        buttons = state; left = l; right = r;
        removeCallbacks(this);
        if (allowed) {
            if (replace) link.replaceGamepad(buttons, left, right);
            else link.gamepad(buttons, left, right);
            repeat();
        }
        if (overlay) invalidate();
    }
    @Override public void run() {
        if (!allowed) return;
        link.gamepad(buttons, left, right);
        repeat();
    }
    private void repeat() {
        if ((buttons | left | right) != 0) postDelayed(this, 150);
    }

    void toggleOverlay() {
        release();
        overlay = !overlay;
        invalidate();
        prefs.edit().putBoolean("overlay", overlay).apply();
    }
    void closeMenu() { if (dialog != null) dialog.dismiss(); }
    void menu() {
        release();
        String[] items = { (overlay ? "关闭" : "打开") + "屏幕手柄",
            instant ? "改用上滑线性扳机 · 力度 0–100%" : "改用直按扳机 · 按下立即 100%",
            (external ? "停用" : "启用") + "蓝牙 / USB 手柄", "实体手柄按键映射", "还原实体手柄映射" };
        dialog = new AlertDialog.Builder(getContext())
            .setTitle(instant ? "屏幕扳机 · 直按满力" : "屏幕扳机 · 上滑加力，下滑减力")
            .setItems(items, (d, i) -> {
                if (i == 0) toggleOverlay();
                if (i == 1) prefs.edit().putBoolean("instant", instant = !instant).apply();
                if (i == 2) prefs.edit().putBoolean("external", external = !external).apply();
                if (i == 3) remap();
                if (i == 4) save(DEFAULT);
            }).setNegativeButton("返回游戏", null).show();
    }
    private void remap() {
        String[] items = new String[NAMES.length];
        for (int i = 0; i < items.length; i++)
            items[i] = NAMES[i] + "      →      " + NAMES[DEFAULT.indexOf(map.charAt(i))];
        dialog = new AlertDialog.Builder(getContext()).setTitle("实体按键  →  游戏按键")
            .setItems(items, (d, from) -> dialog = new AlertDialog.Builder(getContext())
                .setTitle(NAMES[from] + " 映射到 · 自动互换")
                .setItems(NAMES, (dd, to) -> save(swap(map, from, to))).show()).show();
    }
    private void save(String value) {
        map = value;
        prefs.edit().putString("map", map).apply();
        Toast.makeText(getContext(), "已保存手柄映射", Toast.LENGTH_SHORT).show();
    }

    // Consume gamepad D-pad events even without pad permission. They must not
    // fall through to keyboard arrows or navigate the disconnect button.
    boolean key(KeyEvent event) {
        InputDevice d = event.getDevice();
        if (!event.isFromSource(InputDevice.SOURCE_GAMEPAD) && !event.isFromSource(InputDevice.SOURCE_JOYSTICK) &&
            (d == null || (!d.supportsSource(InputDevice.SOURCE_GAMEPAD) &&
                !d.supportsSource(InputDevice.SOURCE_JOYSTICK)))) return false;
        int key = event.getKeyCode(), index = 0;
        while (index < KEYS.length && KEYS[index] != key) index++;
        if (key >= KEYCODE_BUTTON_1 && key <= KEYCODE_BUTTON_16) index = numberedButton(key - KEYCODE_BUTTON_1 + 1);
        if (index == KEYS.length) return KeyEvent.isGamepadButton(key);
        if (!claim(d) || event.getRepeatCount() != 0) return true;
        // Some pads send a binary event as well as a pressure axis.
        if ((index == LT && (has(d, AXIS_LTRIGGER) || has(d, AXIS_BRAKE))) ||
            (index == RT && (has(d, AXIS_RTRIGGER) || has(d, AXIS_GAS)))) return true;
        if (event.getAction() == KeyEvent.ACTION_DOWN) hardware.buttons |= 1 << index;
        else hardware.buttons &= ~(1 << index);
        publish();
        return true;
    }
    private boolean claim(InputDevice d) {
        if (!allowed || !external || !hasWindowFocus() || d == null) return false;
        if (device == -1) device = d.getId();
        return device == d.getId();
    }
    private static boolean has(InputDevice d, int axis) { return d.getMotionRange(axis) != null; }
    private static float axis(InputDevice d, MotionEvent e, int axis, int sample) {
        InputDevice.MotionRange range = d.getMotionRange(axis, e.getSource());
        float v = sample == e.getHistorySize() ? e.getAxisValue(axis) : e.getHistoricalAxisValue(axis, sample);
        return range != null && Math.abs(v) <= range.getFlat() ? 0 : v;
    }
    boolean motion(MotionEvent e) {
        if (!e.isFromSource(InputDevice.SOURCE_JOYSTICK)) return false;
        InputDevice d = e.getDevice();
        if (!claim(d)) return true;
        if (e.getActionMasked() == MotionEvent.ACTION_CANCEL) { removed(d.getId()); return true; }
        int rx = has(d, AXIS_Z) ? AXIS_Z : AXIS_RX, ry = has(d, AXIS_RZ) ? AXIS_RZ : AXIS_RY;
        int brake = has(d, AXIS_LTRIGGER) ? AXIS_LTRIGGER : AXIS_BRAKE;
        int gas = has(d, AXIS_RTRIGGER) ? AXIS_RTRIGGER : AXIS_GAS;
        // A fast trigger tap can be batched with its release.
        for (int i = 0; i <= e.getHistorySize(); i++) {
            hardware.left = stick(axis(d,e,AXIS_X,i), axis(d,e,AXIS_Y,i));
            hardware.right = stick(axis(d,e,rx,i), axis(d,e,ry,i));
            hardware.hat = directions(axis(d,e,AXIS_HAT_X,i), axis(d,e,AXIS_HAT_Y,i));
            hardware.lt = trigger(axis(d,e,brake,i), false);
            hardware.rt = trigger(axis(d,e,gas,i), false);
            publish();
        }
        return true;
    }

    // Coordinates are in logical units above the bottom edge. Keep a clear
    // strip for the toolbar even in narrow split-screen windows.
    @Override protected void onSizeChanged(int w, int h, int ow, int oh) {
        release();
        float dp = getResources().getDisplayMetrics().density;
        boolean portrait = h > w;
        scale = Math.min(dp, Math.min(w / (portrait ? 340f : 520f),
            Math.max(0, h - 50*dp) / (portrait ? 366f : 254f)));
        if (scale == 0) return;
        float width = w / scale;
        int top = portrait ? 358 : 246;
        for (int i = 0; i < 2; i++) {
            float edge = i == 0 ? 0 : width, sign = i == 0 ? 1 : -1;
            area(LT+i, edge + sign*34, top-55, 50, 110);
            area(8+i, edge + sign*99, top-21, 62, 42);
            area(6+i, edge + sign*99, top-70, 54, 40);
            area(5-i, width/2 - (portrait ? 0 : 40*sign), top-21-(portrait ? i*49 : 0), 70, 40);
        }
        area(LEFT, portrait ? 91 : 70, 62, 110, 110);
        area(RIGHT, width - (portrait ? 91 : 197), 62, 110, 110);
        area(CROSS, portrait ? 94 : 196, portrait ? 185 : 68, 116, 116);
        float x = width - (portrait ? 94 : 74), y = portrait ? 185 : 68;
        area(12, x, y-43, 43, 43); area(13, x+43, y, 43, 43);
        area(14, x-43, y, 43, 43); area(15, x, y+43, 43, 43);
    }
    private void area(int key, float x, float y, float w, float h) {
        areas[key].set(x-w/2, -y-h/2, x+w/2, -y+h/2);
    }
    @Override public boolean onTouchEvent(MotionEvent e) {
        if (!allowed || !overlay || !hasWindowFocus() || scale == 0) return false;
        int action = e.getActionMasked(), i = e.getActionIndex();
        if (action == MotionEvent.ACTION_CANCEL) { fingers.clear(); touch.clear(); publish(true); return true; }
        if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_POINTER_DOWN) {
            float x = e.getX(i)/scale, y = (e.getY(i)-getHeight())/scale;
            for (int k = 4; k < areas.length; k++) if (areas[k].contains(x, y)) {
                if (fingers.indexOfValue(k) < 0) fingers.put(e.getPointerId(i), k);
                break;
            }
        } else if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP) {
            fingers.delete(e.getPointerId(i));
        }
        touch.clear();
        for (int n = 0; n < e.getPointerCount(); n++) {
            int k = fingers.get(e.getPointerId(n), -1);
            if (k < 0) continue;
            RectF r = areas[k];
            float x = e.getX(n)/scale-r.centerX(), y = (e.getY(n)-getHeight())/scale-r.centerY();
            touch.touch(k, x, y, instant);
        }
        publish();
        return true;
    }

    private void label(Canvas c, String s, float x, float y, int size) {
        paint.setColor(0xffffffff); paint.setTextSize(size);
        c.drawText(s, x, y-(paint.ascent()+paint.descent())/2, paint);
    }
    @Override protected void onDraw(Canvas c) {
        if (!allowed || !overlay || scale == 0) return;
        c.save(); c.translate(0, getHeight()); c.scale(scale, scale);
        for (int k = 4; k < areas.length; k++) {
            RectF r = areas[k];
            float x = r.centerX(), y = r.centerY(), radius = k < LT ? 13 : k <= RT ? 16 : r.width()/2;
            paint.setColor(k < LEFT && (buttons & (1 << k)) != 0 ? 0xe52672ed : 0x9510213a);
            c.drawRoundRect(r, radius, radius, paint);
            paint.setStyle(Paint.Style.STROKE); paint.setColor(0xaaffffff); paint.setStrokeWidth(1);
            c.drawRoundRect(r, radius, radius, paint); paint.setStyle(Paint.Style.FILL);
            if (k == LT || k == RT) {
                int force = (buttons >>> (k == LT ? 16 : 24)) & 255;
                paint.setColor(k == LT ? 0xceeb4157 : 0xce008568);
                float bottom = r.bottom-3;
                c.drawRoundRect(r.left+3, bottom-(r.height()-6)*force/255, r.right-3, bottom, 13, 13, paint);
                label(c, NAMES[k], x, y-33, 15);
                label(c, Math.round(force*100f/255)+"%", x, y, 14);
                label(c, instant ? "直按" : "上滑", x, y+33, 12);
            } else if (k == CROSS) {
                for (int n = 0; n < 4; n++) {
                    float hx = x+(n == 2 ? -35 : n == 3 ? 35 : 0);
                    float hy = y+(n == 0 ? -35 : n == 1 ? 35 : 0);
                    if ((buttons & (1 << n)) != 0) {
                        paint.setColor(0xe52672ed); c.drawCircle(hx, hy, 19, paint);
                    }
                    label(c, NAMES[n], hx, hy, 14);
                }
            } else if (k >= LEFT) {
                int stick = k == LEFT ? left : right;
                x += (short)stick * 30f/32768; y -= (short)(stick >>> 16) * 30f/32768;
                paint.setColor(stick == 0 ? 0xb3577392 : 0xe52672ed);
                c.drawCircle(x, y, 23, paint);
                label(c, k == LEFT ? "L" : "R", x, y, 16);
            } else label(c, NAMES[k], x, y, k >= 12 ? 18 : 14);
        }
        c.restore();
    }
}
