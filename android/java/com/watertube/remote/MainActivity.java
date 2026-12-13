package com.watertube.remote;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Process;
import android.view.WindowInsets;
import android.webkit.CookieManager;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.Toast;
import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.util.Collections;

public final class MainActivity extends Activity {
    private static final String ORIGIN = "https://appassets.androidplatform.net/";
    private static final int PICK_DOCUMENT = 41;
    private WebView webView;
    private ValueCallback<Uri[]> pendingFile;

    // Resolve only the listed packaged resources. No JavaScript-to-Java bridge,
    // external navigation, file access or platform permission prompts.
    private final class PackagedAssets extends WebViewClient {
        private WebResourceResponse blocked() {
            return new WebResourceResponse("text/plain", "UTF-8", 403, "Blocked",
                Collections.emptyMap(), new ByteArrayInputStream(new byte[0]));
        }

        @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            String url = request.getUrl().toString();
            return !(ORIGIN + "index.html#connect").equals(url) && !(ORIGIN + "index.html#devices").equals(url);
        }

        @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
            Uri uri = request.getUrl();
            String url = uri.toString();
            if (!"GET".equals(request.getMethod()) || !url.startsWith(ORIGIN)) return blocked();
            String name = url.substring(ORIGIN.length());
            String mime;
            switch (name) {
                case "index.html": mime = "text/html"; break;
                case "styles.css": mime = "text/css"; break;
                case "icon.svg": mime = "image/svg+xml"; break;
                case "manifest.webmanifest": mime = "application/manifest+json"; break;
                case "js/app.js":
                case "js/native-peer.js": mime = "application/javascript"; break;
                case "fonts/HarmonyOS_Sans_SC_Regular.ttf":
                case "fonts/HarmonyOS_Sans_SC_Bold.ttf": mime = "font/ttf"; break;
                case "fonts/LICENSE.txt": mime = "text/plain"; break;
                default: return blocked();
            }
            try {
                return new WebResourceResponse(mime, "font/ttf".equals(mime) ? null : "UTF-8", 200, "OK",
                    Collections.singletonMap("X-Content-Type-Options", "nosniff"), getAssets().open("public/" + name));
            } catch (IOException ignored) {
                return blocked();
            }
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        WebView.setWebContentsDebuggingEnabled(false);
        webView = new WebView(this);
        WebSettings settings = webView.getSettings();
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(true);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        settings.setJavaScriptCanOpenWindowsAutomatically(false);
        CookieManager.getInstance().setAcceptCookie(false);
        webView.setWebViewClient(new PackagedAssets());
        webView.setWebChromeClient(new WebChromeClient() {
            @Override public void onPermissionRequest(PermissionRequest request) { request.deny(); }

            @Override public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> result,
                                                        FileChooserParams params) {
                if (pendingFile != null || view != webView || !controllerLoaded() ||
                        params.getMode() != FileChooserParams.MODE_OPEN || params.isCaptureEnabled()) return false;
                pendingFile = result;
                Intent picker = new Intent(Intent.ACTION_OPEN_DOCUMENT)
                    .addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                try {
                    startActivityForResult(picker, PICK_DOCUMENT);
                } catch (ActivityNotFoundException | SecurityException unavailable) {
                    finishPicker(null);
                    Toast.makeText(MainActivity.this, "无法打开系统文件选择器。", Toast.LENGTH_SHORT).show();
                }
                return true;
            }
        });
        if (Build.VERSION.SDK_INT >= 35) {
            // Edge-to-edge is enforced on Android 15+. Resize the WebView itself
            // for the keyboard, then zero the handled insets so the web viewport
            // doesn't subtract them again. Keep dispatching when the IME closes.
            FrameLayout root = new FrameLayout(this);
            root.setOnApplyWindowInsetsListener((view, insets) -> {
                int types = WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout()
                    | WindowInsets.Type.ime();
                android.graphics.Insets safe = insets.getInsets(types);
                view.setPadding(safe.left, safe.top, safe.right, safe.bottom);
                return new WindowInsets.Builder(insets).setInsets(types, android.graphics.Insets.NONE).build();
            });
            root.addView(webView, FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT);
            setContentView(root);
        } else {
            // On earlier versions the non-edge-to-edge window handles adjustResize.
            setContentView(webView);
        }
        webView.loadUrl(ORIGIN + "index.html");
    }

    private boolean controllerLoaded() {
        String url = webView == null ? null : webView.getUrl();
        return url != null && (ORIGIN + "index.html").equals(url.split("#", 2)[0]);
    }

    private void finishPicker(Uri selected) {
        ValueCallback<Uri[]> callback = pendingFile;
        pendingFile = null;
        if (callback != null) callback.onReceiveValue(selected == null ? null : new Uri[] { selected });
    }

    @Override protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (requestCode != PICK_DOCUMENT) {
            super.onActivityResult(requestCode, resultCode, data);
            return;
        }
        if (pendingFile == null) return;
        if (resultCode != RESULT_OK || data == null || !controllerLoaded()) {
            finishPicker(null);
            return;
        }
        // Only pass a single document with an explicit temporary URI grant.
        // WebView still cannot navigate to content:// or file:// URLs.
        Uri uri = data.getData();
        if (uri != null && "content".equals(uri.getScheme()) && uri.getAuthority() != null &&
                !uri.getAuthority().equals(getPackageName()) &&
                (data.getClipData() == null || data.getClipData().getItemCount() <= 1) &&
                checkUriPermission(uri, Process.myPid(), Process.myUid(),
                    Intent.FLAG_GRANT_READ_URI_PERMISSION) == PackageManager.PERMISSION_GRANTED) {
            finishPicker(uri);
        } else {
            finishPicker(null);
            Toast.makeText(this, "请选择一个可读取的文件。", Toast.LENGTH_SHORT).show();
        }
    }

    @Override protected void onPause() {
        if (webView != null) webView.onPause();
        super.onPause();
    }

    @Override protected void onResume() {
        super.onResume();
        if (webView != null) webView.onResume();
    }

    @Override protected void onDestroy() {
        finishPicker(null);
        if (webView != null) {
            webView.stopLoading();
            if (webView.getParent() instanceof android.view.ViewGroup) {
                ((android.view.ViewGroup) webView.getParent()).removeView(webView);
            }
            webView.destroy();
            webView = null;
        }
        super.onDestroy();
    }
}
