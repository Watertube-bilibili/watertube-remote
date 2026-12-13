package com.watertube.remote;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Rect;
import android.view.View;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

/** Publish complete images. A busy UI displays only the newest decoded frame. */
final class LanRenderer extends View {
    final Rect area = new Rect();
    private final Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Object gate = new Object();
    private final ExecutorService pool = Executors.newFixedThreadPool(
        Math.min(6, Math.max(2, Runtime.getRuntime().availableProcessors() - 1)));
    private final List<Callable<Void>> workers = new ArrayList<>();
    private final BitmapFactory.Options[] options = new BitmapFactory.Options[8];
    private Bitmap surface;
    private Canvas compositor;
    private int[] pixels;
    private int serial, previous;
    private boolean ready;
    private volatile int shown;
    private volatile int received;

    LanRenderer(Context context) {
        super(context);
        setBackgroundColor(Color.BLACK);
        setWillNotDraw(false);
    }

    void begin(LanProtocol video) {
        surface = Bitmap.createBitmap(video.width, video.height, Bitmap.Config.ARGB_8888);
        surface.setDensity(Bitmap.DENSITY_NONE);
        compositor = new Canvas(surface);
        if ((video.flags & LanProtocol.RUNS) != 0) pixels = new int[video.width * video.height];
        for (int i = 0; i < options.length; i++) {
            final int index = i;
            BitmapFactory.Options op = options[i] = new BitmapFactory.Options();
            op.inMutable = true;
            op.inScaled = false;
            op.inPreferredConfig = Bitmap.Config.ARGB_8888;
            workers.add(() -> {
                LanProtocol.Patch patch = video.patches[index];
                if (patch.runs) video.expand(patch, pixels);
                else {
                    if (op.inBitmap != null && op.inBitmap.getAllocationByteCount() < video.width * patch.rows * 4) {
                        op.inBitmap.recycle();
                        op.inBitmap = null;
                    }
                    Bitmap image = BitmapFactory.decodeByteArray(video.payload, patch.offset, patch.size, op);
                    if (image == null || image.getWidth() != video.width || image.getHeight() != patch.rows)
                        throw new IOException("图像分区解码失败");
                    image.setDensity(Bitmap.DENSITY_NONE);
                    op.inBitmap = image;
                }
                return null;
            });
        }
    }

    void apply(LanProtocol video) throws IOException {
        try {
            if (video.count == 1) workers.get(0).call();
            else {
                List<Future<Void>> results = pool.invokeAll(workers.subList(0, video.count));
                for (Future<Void> result : results) result.get();
            }
        } catch (InterruptedException interrupted) {
            Thread.currentThread().interrupt();
            throw new IOException(interrupted);
        } catch (ExecutionException failed) {
            throw new IOException(failed.getCause());
        } catch (Exception failed) { throw new IOException(failed); }
        synchronized (gate) {
            for (int i = 0; i < video.count; i++) {
                LanProtocol.Patch patch = video.patches[i];
                if (patch.runs) surface.setPixels(pixels, patch.y * video.width, video.width,
                    0, patch.y, video.width, patch.rows);
                else compositor.drawBitmap(options[i].inBitmap, 0f, patch.y, null);
            }
            serial++;
            ready = true;
            received++;
        }
        postInvalidateOnAnimation();
    }

    @Override protected void onDraw(Canvas canvas) {
        synchronized (gate) {
            if (!ready || surface == null) { area.setEmpty(); return; }
            float scale = Math.min((float)getWidth() / surface.getWidth(), (float)getHeight() / surface.getHeight());
            int w = Math.round(surface.getWidth() * scale), h = Math.round(surface.getHeight() * scale);
            int x = (getWidth() - w) / 2, y = (getHeight() - h) / 2;
            area.set(x, y, x + w, y + h);
            canvas.drawBitmap(surface, null, area, paint);
            if (previous != serial) { shown++; previous = serial; }
        }
    }

    int received() { return received; }
    int shown() { return shown; }

    void blank() {
        synchronized (gate) {
            ready = false;
            if (surface != null) surface.eraseColor(Color.BLACK);
        }
        postInvalidateOnAnimation();
    }

    // Invoked by the reader only, after apply() has completed.
    void finish() {
        pool.shutdown();
        blank();
        synchronized (gate) { surface = null; compositor = null; pixels = null; }
        workers.clear();
        for (BitmapFactory.Options op : options)
            if (op != null && op.inBitmap != null) { op.inBitmap.recycle(); op.inBitmap = null; }
    }
}
