package com.watertube.remote;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.hardware.input.InputManager;
import android.os.Build;
import android.os.Bundle;
import android.text.InputFilter;
import android.text.InputType;
import android.view.Display;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;
import java.io.IOException;
import java.util.Locale;

import static com.watertube.remote.LanProtocol.*;

/** Native, receive-only video and audio. An approved user can also send game input. */
public final class LanActivity extends Activity implements InputManager.InputDeviceListener {
    private static final int INK = 0xff182744, SUBTLE = 0xff506787, BLUE = 0xff1d62d9;
    private static final int WHITE = Color.WHITE, FILL = -1, WRAP = -2;
    private Typeface regular, bold;
    private FrameLayout root;
    private ScrollView form;
    private TextView status;
    private EditText invite;
    private Button start, paste;
    private Game current;
    private boolean paused = true, focused;
    private InputManager devices;

    static Typeface typeface(Context context, boolean heavy) {
        String file = "public/fonts/HarmonyOS_Sans_SC_" + (heavy ? "Bold" : "Regular") + ".ttf";
        try { return Typeface.createFromAsset(context.getAssets(), file); }
        catch (RuntimeException missing) { return heavy ? Typeface.DEFAULT_BOLD : Typeface.DEFAULT; }
    }
    private int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
    private GradientDrawable sheet(int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius));
        return bg;
    }
    private TextView text(String caption, int size, int color, boolean heavy) {
        TextView v = new TextView(this);
        v.setText(caption); v.setTextColor(color); v.setTextSize(size);
        v.setTypeface(heavy ? bold : regular);
        v.setLineSpacing(dp(2), 1f);
        return v;
    }
    private Button button(String caption, int color, int fill, Runnable action) {
        Button b = new Button(this);
        b.setAllCaps(false); b.setMinHeight(0); b.setMinimumHeight(0);
        b.setMinWidth(0); b.setMinimumWidth(0);
        b.setText(caption); b.setTextSize(14); b.setTypeface(bold); b.setSingleLine(true);
        b.setPadding(dp(4), 0, dp(4), 0); b.setTextColor(color);
        b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x304086ed), sheet(fill, 11), null));
        b.setOnClickListener(v -> action.run());
        b.setStateListAnimator(null);
        return b;
    }
    private LinearLayout stack() {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        return box;
    }
    private void row(LinearLayout column, View view, int gap) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(FILL, WRAP);
        params.topMargin = dp(gap);
        column.addView(view, params);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        devices = getSystemService(InputManager.class);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        regular = typeface(this, false); bold = typeface(this, true);
        root = new FrameLayout(this);
        if (Build.VERSION.SDK_INT >= 35) root.setOnApplyWindowInsetsListener((v, insets) -> {
            android.graphics.Insets i = insets.getInsets(WindowInsets.Type.systemBars()
                | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
            v.setPadding(i.left, i.top, i.right, i.bottom);
            return insets;
        });
        form = new ScrollView(this);
        form.setBackgroundColor(0xfff2f6fd);
        form.setFillViewport(true);
        LinearLayout column = stack();
        column.setPadding(dp(20), dp(14), dp(20), dp(18));
        column.addView(button("‹   远程连接", BLUE, 0xffe5eeff, this::finish), dp(112), dp(44));
        row(column, text("局域网串流", 26, INK, true), 22);
        row(column, text("连接家里的游戏电脑，接收画面和系统声音。", 14, SUBTLE, false), 5);
        LinearLayout card = stack();
        card.setBackground(sheet(WHITE, 18));
        card.setPadding(dp(17), dp(19), dp(17), dp(18));
        card.addView(text("一次性串流码", 16, INK, true));
        row(card, text("在同一局域网的 Windows 电脑上打开「局域网串流」，选择发送画面并生成串流码。", 13, SUBTLE, false), 8);
        invite = new EditText(this);
        invite.setHint("WTL3-… 或 WTL2-…"); invite.setTextColor(INK); invite.setHintTextColor(SUBTLE);
        invite.setSingleLine(); invite.setTypeface(regular); invite.setTextSize(15);
        invite.setSaveEnabled(false);
        invite.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        invite.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS |
            InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD);
        invite.setImeOptions(EditorInfo.IME_ACTION_GO | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        invite.setFilters(new InputFilter[]{new InputFilter.LengthFilter(80)});
        invite.setPadding(dp(12), 0, dp(12), 0);
        invite.setBackground(sheet(0xfff1f5fb, 10));
        invite.setOnEditorActionListener((v, action, event) -> {
            if (action != EditorInfo.IME_ACTION_GO) return false;
            connect(); return true;
        });
        LinearLayout.LayoutParams field = new LinearLayout.LayoutParams(FILL, dp(50));
        field.topMargin = dp(17);
        card.addView(invite, field);
        LinearLayout actions = new LinearLayout(this);
        paste = button("粘贴", BLUE, 0xffeaf1ff, this::paste);
        start = button("连接电脑", WHITE, BLUE, this::connect);
        actions.addView(paste, dp(79), dp(48));
        LinearLayout.LayoutParams main = new LinearLayout.LayoutParams(0, dp(48), 1);
        main.leftMargin = dp(10);
        actions.addView(start, main);
        row(card, actions, 13);
        status = text("仅连接可信电脑。声音、键鼠和手柄由电脑端单独授权。", 13, SUBTLE, false);
        row(card, status, 15);
        row(column, card, 22);
        row(column, text("游戏操作", 16, INK, true), 22);
        row(column, text("用 WTL3 串流码连接后，点「手柄」切换屏幕手柄或映射蓝牙、USB 手柄。LT 刹车、RT 油门，上滑加力，松手归零，也可改成直按满力。", 14, SUBTLE, false), 6);
        row(column, text("键鼠模式下左侧移动，中间滑动转向。返回键释放锁鼠，点左上角帧率收起工具栏。", 14, SUBTLE, false), 6);
        row(column, text("使用 HarmonyOS Sans SC  ·  字体许可见远程连接页面", 11, SUBTLE, false), 22);
        form.addView(column, FILL, WRAP);
        root.addView(form, FILL, FILL);
        setContentView(root);
        if (Build.VERSION.SDK_INT >= 33)
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
                android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, this::back);
    }

    private void paste() {
        try {
            ClipData clip = getSystemService(ClipboardManager.class).getPrimaryClip();
            CharSequence value = clip == null || clip.getItemCount() == 0 ? null : clip.getItemAt(0).getText();
            if (value != null && value.length() <= 80) {
                invite.setText(value.toString().trim()); invite.setSelection(invite.length()); return;
            }
        } catch (RuntimeException denied) { /* Offer manual input. */ }
        status.setText("没有可用的串流码，请手动粘贴。");
    }

    private void connect() {
        if (current != null) { disconnect("已取消连接。"); return; }
        Invite code;
        try { code = new Invite(invite.getText().toString().trim()); }
        catch (IOException invalid) { status.setText("请使用 Windows 端生成的完整 WTL3 或 WTL2 串流码。"); return; }
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(invite.getWindowToken(), 0);
        invite.setEnabled(false); paste.setEnabled(false); paste.setAlpha(.5f);
        start.setText("取消连接"); status.setText("正在核验串流码和发送端证书…");
        current = new Game(code);
        new Thread(current.link, "WaterTube LAN receiver").start();
    }

    private void disconnect(String message) {
        Game game = current;
        if (game == null) return;
        current = null;
        game.pad.release();
        game.gamepad.closeMenu(); game.gamepad.allow(false);
        game.link.close(); game.sound.close();
        game.scene.removeCallbacks(game);
        root.removeView(game.scene);
        getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        refresh(false);
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_VISIBLE);
        form.setVisibility(View.VISIBLE);
        invite.setEnabled(true); invite.setText("");
        paste.setEnabled(true); paste.setAlpha(1f); start.setText("连接电脑"); status.setText(message);
    }

    private void refresh(boolean gaming) {
        Display screen = getWindowManager().getDefaultDisplay();
        Display.Mode active = screen.getMode();
        float hz = 0;
        if (gaming) for (Display.Mode mode : screen.getSupportedModes())
            if (mode.getPhysicalHeight() == active.getPhysicalHeight() &&
                mode.getPhysicalWidth() == active.getPhysicalWidth()) hz = Math.max(hz, mode.getRefreshRate());
        WindowManager.LayoutParams options = getWindow().getAttributes();
        options.preferredRefreshRate = hz;
        getWindow().setAttributes(options);
    }

    private final class Game implements LanLink.Listener, Runnable {
        final LanLink link;
        final FrameLayout scene;
        final LanRenderer picture;
        final LanPad pad;
        final LanGamepad gamepad;
        final LanSound sound;
        final Button mute, controls, mouse;
        final TextView stats, banner;
        int flags, frames, draws;
        boolean muted, keyboard = true, visible, playbackError, compact;
        long time;
        String resolution;

        Game(Invite code) {
            link = new LanLink(code, this);
            sound = new LanSound(() -> ui(() -> {
                playbackError = true; update();
                Toast.makeText(LanActivity.this, "此设备无法播放系统声音。", Toast.LENGTH_SHORT).show();
            }));
            scene = new FrameLayout(LanActivity.this);
            scene.setBackgroundColor(Color.BLACK);
            picture = new LanRenderer(LanActivity.this);
            pad = new LanPad(LanActivity.this, link, picture.area, bold, this::update);
            gamepad = new LanGamepad(LanActivity.this, link, bold);
            scene.addView(picture, FILL, FILL);
            scene.addView(pad, FILL, FILL);
            scene.addView(gamepad, FILL, FILL);
            banner = text("正在等待首帧…", 17, WHITE, true);
            banner.setGravity(Gravity.CENTER);
            scene.addView(banner, FILL, FILL);
            LinearLayout bar = new LinearLayout(LanActivity.this);
            bar.setGravity(Gravity.CENTER_VERTICAL);
            bar.setBackgroundColor(0xc20c1729);
            bar.setPadding(dp(6), dp(3), dp(6), dp(3));
            stats = text("正在接收…", 11, WHITE, false);
            stats.setGravity(Gravity.CENTER_VERTICAL); stats.setMaxLines(2);
            bar.addView(stats, new LinearLayout.LayoutParams(0, dp(43), 1));
            mute = tool(bar, "静音", () -> { muted = !muted; applySound(); update(); });
            tool(bar, "手柄", () -> {
                if ((flags & PAD) != 0) gamepad.menu();
                else Toast.makeText(LanActivity.this, "请用 WTL3 串流码连接，并在电脑端允许手柄。", Toast.LENGTH_LONG).show();
            });
            controls = tool(bar, "直触", () -> {
                if ((flags & PAD) != 0 && gamepad.overlay) gamepad.toggleOverlay();
                else { keyboard = !keyboard; pad.game(keyboard); }
                update();
            });
            mouse = tool(bar, "锁鼠", () -> {
                if (pad.hasPointerCapture()) pad.release();
                else { pad.requestFocus(); pad.requestPointerCapture(); }
            });
            tool(bar, "断开", () -> disconnect("串流已结束。")).setBackground(sheet(0xffaf3555, 10));
            scene.addView(bar, FILL, WRAP);
            stats.setContentDescription("收起串流工具栏");
            stats.setOnClickListener(v -> {
                compact = !compact;
                for (int i = 1; i < bar.getChildCount(); i++)
                    bar.getChildAt(i).setVisibility(compact ? View.GONE : View.VISIBLE);
                bar.getLayoutParams().width = compact ? dp(56) : FILL;
                bar.requestLayout();
                stats.setContentDescription(compact ? "展开串流工具栏" : "收起串流工具栏");
                stats.setText(compact ? "  •••" : resolution);
            });
        }
        private Button tool(LinearLayout bar, String caption, Runnable action) {
            Button button = button(caption, WHITE, 0xff294263, action);
            button.setTextSize(12);
            LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(dp(46), dp(42));
            p.leftMargin = dp(4); bar.addView(button, p);
            return button;
        }
        void ui(Runnable work) {
            runOnUiThread(() -> { if (current == this && !isDestroyed()) work.run(); });
        }
        void applySound() { sound.mute(paused || muted || (flags & AUDIO) == 0); }
        void update() {
            boolean active = visible && !paused && focused;
            boolean input = active && (flags & INPUT) != 0;
            boolean overlay = (flags & PAD) != 0 && gamepad.overlay;
            gamepad.allow(active && (flags & PAD) != 0);
            pad.allow(input && !overlay);
            controls.setEnabled(input); mouse.setEnabled(input && !overlay);
            controls.setText(overlay || !input ? "键鼠" : keyboard ? "直触" : "按键");
            controls.setAlpha(input ? 1f : .55f);
            mouse.setText(pad.hasPointerCapture() ? "解锁" : "锁鼠");
            mouse.setAlpha(mouse.isEnabled() ? 1f : .55f);
            mute.setEnabled(!playbackError && (flags & AUDIO) != 0);
            mute.setText(!mute.isEnabled() ? "无声" : muted ? "出声" : "静音");
            banner.setVisibility(visible ? View.GONE : View.VISIBLE);
        }
        @Override public void waiting() { ui(() -> status.setText("请在电脑上确认本次串流，最多等待 30 秒。")); }
        @Override public void open(LanProtocol video) {
            picture.begin(video);
            int accepted = video.flags;
            resolution = video.width + "×" + video.height;
            ui(() -> {
                flags = accepted;
                applySound(); update();
                invite.setText(""); form.setVisibility(View.GONE);
                root.addView(scene, FILL, FILL);
                getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                refresh(true);
                getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_FULLSCREEN |
                    View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
                time = android.os.SystemClock.elapsedRealtime();
                scene.postDelayed(this, 1000);
            });
        }
        @Override public void frame(LanProtocol video) throws IOException {
            picture.apply(video);
        }
        @Override public void ready() { ui(() -> { visible = true; update(); }); }
        @Override public void audio(byte[] bytes) { sound.submit(bytes); }
        @Override public void flags(int value) {
            if ((value & AUDIO) == 0) sound.clear();
            ui(() -> { flags = value; applySound(); update(); });
        }
        @Override public void blank() {
            picture.blank(); sound.clear();
            ui(() -> { visible = false; banner.setText("电脑已暂停串流"); update(); });
        }
        @Override public void ended(String reason) {
            sound.close(); picture.finish();
            ui(() -> disconnect(reason));
        }
        @Override public void run() {
            if (current != this) return;
            int received = picture.received(), shown = picture.shown();
            long now = android.os.SystemClock.elapsedRealtime();
            double factor = 1000.0 / Math.max(1, now - time);
            if (!compact) stats.setText(String.format(Locale.ROOT, "%s\n绘%.0f 收%.0f FPS", resolution,
                (shown - draws) * factor, (received - frames) * factor));
            draws = shown; frames = received; time = now;
            scene.postDelayed(this, 1000);
        }
    }

    @Override public boolean dispatchKeyEvent(KeyEvent e) {
        if (current != null && (current.gamepad.key(e) || current.pad.keyEvent(e))) return true;
        return super.dispatchKeyEvent(e);
    }
    @Override public boolean dispatchGenericMotionEvent(MotionEvent event) {
        if (current != null && current.gamepad.motion(event)) return true;
        return super.dispatchGenericMotionEvent(event);
    }
    private void back() {
        if (current == null) finish();
        else if (current.pad.hasPointerCapture()) current.pad.release();
        else disconnect("已退出串流。");
    }
    @Override public void onBackPressed() { back(); }
    @Override public void onInputDeviceAdded(int id) {}
    @Override public void onInputDeviceChanged(int id) {
        if (current != null) current.gamepad.removed(id);
    }
    @Override public void onInputDeviceRemoved(int id) {
        // A disconnected keyboard or mouse may never deliver its up event.
        if (current != null) { current.gamepad.removed(id); current.pad.release(); }
    }
    @Override public void onWindowFocusChanged(boolean focus) {
        super.onWindowFocusChanged(focus);
        focused = focus;
        if (current != null) current.update();
    }
    @Override protected void onPause() {
        paused = true;
        if (current != null) { current.update(); current.applySound(); }
        if (devices != null) devices.unregisterInputDeviceListener(this);
        super.onPause();
    }
    @Override protected void onResume() {
        super.onResume();
        if (devices != null) devices.registerInputDeviceListener(this, null);
        paused = false;
        focused = hasWindowFocus();
        if (current != null) { current.update(); current.applySound(); }
    }
    @Override protected void onStop() {
        disconnect("窗口已离开前台，串流已断开。");
        super.onStop();
    }
    @Override protected void onDestroy() {
        disconnect("已退出串流。");
        super.onDestroy();
    }
}
