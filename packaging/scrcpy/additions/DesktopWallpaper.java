package com.genymobile.scrcpy;

import com.genymobile.scrcpy.display.DisplayInfo;
import com.genymobile.scrcpy.model.Size;
import com.genymobile.scrcpy.wrappers.ServiceManager;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.view.Surface;
import android.view.SurfaceControl;

import java.io.BufferedReader;
import java.io.File;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.List;
import java.util.concurrent.Executor;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Part of PixelDesktopBridge, not of scrcpy: gives the desktop a wallpaper of its own.
 * <p>
 * Android has one wallpaper for the phone and its desktop. This one is no wallpaper to Android at all, but a picture that lies between Android's
 * wallpaper and the windows of a single display. The phone's own wallpaper is neither read nor changed, and nothing is stored on the phone: when
 * this process ends, the picture is gone.
 * <p>
 * Android gives an area to one organizer at a time. If another one takes it over, Android replaces the layer of the area, and a window that is
 * being moved at that moment stays behind in the old layer, invisible. So this must not take an area that Android's own window shell uses, such as
 * the one around the wallpaper and all windows. Nobody else asks for the areas that hold single windows, and one of those holds the wallpaper.
 * <p>
 * Argument: the display. Standard input: lines with "picture BASE64". For each there is a line of output, "ok ..." or "error ...". The process ends
 * with its input, so also when the computer goes away.
 */
public final class DesktopWallpaper {

    /** DisplayAreaOrganizer.FEATURE_WINDOW_TOKENS: the areas that hold windows of the system, by their type. */
    private static final int AREAS = 2;

    /**
     * Such an area is called after the first and the last kind of window in it, counted from the back. The wallpaper is number 1. Some versions of
     * Android add the number of the layer: "Leaf:0:1#107".
     */
    private static final Pattern AREA_NAME = Pattern.compile("name=Leaf:(\\d+):(\\d+)\\b");
    private static final int WALLPAPER = 1;

    /** Android counts the windows of an area from 0. This is above all of them. */
    private static final int ABOVE_WALLPAPER = 1_000_000;

    /** Larger than any display, for the plain colour below the picture. */
    private static final int EVERYWHERE = 20000;
    private static final int TILE = 16;

    /** How often to see whether the size of the display has changed. */
    private static final long LOOK_INTERVAL = 200;

    private final int displayId;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private Object organizer; // must not be collected: Android takes the area back otherwise
    private SurfaceControl area;
    private SurfaceControl colour;
    private SurfaceControl shown;
    private Bitmap picture;
    private Size size;

    private DesktopWallpaper(int displayId) {
        this.displayId = displayId;
    }

    public static void main(String... args) {
        try {
            // The classes are loaded; do not leave the file behind.
            if (!new File(System.getProperty("java.class.path")).delete()) {
                System.err.println("could not delete the helper");
            }
            Looper.prepareMainLooper();
            DesktopWallpaper wallpaper = new DesktopWallpaper(Integer.parseInt(args[0]));
            wallpaper.findArea();
            Thread reader = new Thread(wallpaper::read, "reader");
            reader.setDaemon(true);
            reader.start();
            System.out.println("ready");
            Looper.loop();
        } catch (Throwable e) {
            System.out.println("error " + describe(e));
        }
        System.exit(1);
    }

    private static String describe(Throwable e) {
        Throwable cause = e;
        while (cause.getCause() != null) {
            cause = cause.getCause();
        }
        return cause.toString().replace('\n', ' ');
    }

    private void findArea() throws ReflectiveOperationException {
        Class<?> type = Class.forName("android.window.DisplayAreaOrganizer");
        Executor executor = handler::post;
        organizer = type.getConstructor(Executor.class).newInstance(executor);
        List<?> areas = (List<?>) type.getMethod("registerOrganizer", int.class).invoke(organizer, AREAS);
        StringBuilder others = new StringBuilder();
        for (Object found : areas) {
            Object info = found.getClass().getMethod("getDisplayAreaInfo").invoke(found);
            if (info.getClass().getField("displayId").getInt(info) == displayId) {
                SurfaceControl layer = (SurfaceControl) found.getClass().getMethod("getLeash").invoke(found);
                Matcher name = AREA_NAME.matcher(layer.toString());
                if (name.find() && Integer.parseInt(name.group(1)) <= WALLPAPER && Integer.parseInt(name.group(2)) >= WALLPAPER) {
                    area = layer;
                } else {
                    others.append(' ').append(layer);
                }
            }
        }
        if (area == null) {
            throw new IllegalStateException("the display has no place for a wallpaper, only" + others);
        }
    }

    private void read() {
        try (BufferedReader input = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.US_ASCII))) {
            String line;
            while ((line = input.readLine()) != null) {
                String request = line;
                handler.post(() -> answer(request));
            }
        } catch (IOException e) {
            // The computer is gone.
        }
        leave();
    }

    /** With this process Android takes the areas back and replaces their layers, so nothing should move at that moment. */
    private static void leave() {
        try {
            Quiet.await();
        } catch (ReflectiveOperationException | InterruptedException e) {
            // Then without waiting.
        }
        System.exit(0);
    }

    private void answer(String request) {
        try {
            if (!request.startsWith("picture ")) {
                throw new IllegalArgumentException("unknown command");
            }
            byte[] data = Base64.decode(request.substring("picture ".length()), Base64.DEFAULT);
            Bitmap decoded = BitmapFactory.decodeByteArray(data, 0, data.length);
            if (decoded == null) {
                throw new IllegalArgumentException("not a picture");
            }
            picture = decoded;
            show(readSize());
            handler.removeCallbacksAndMessages(this);
            look();
            System.out.println("ok picture " + size);
        } catch (Throwable e) {
            System.out.println("error " + describe(e));
        }
    }

    private Size readSize() {
        DisplayInfo info = ServiceManager.getDisplayManager().getDisplayInfo(displayId);
        return info == null ? null : info.getSize();
    }

    private void look() {
        Size now = readSize();
        if (now == null) {
            // The desktop has been closed.
            leave();
            return;
        }
        if (!now.equals(size)) {
            show(now);
        }
        handler.postAtTime(this::look, this, SystemClock.uptimeMillis() + LOOK_INTERVAL);
    }

    private void show(Size display) {
        if (display == null) {
            throw new IllegalStateException("the display is gone");
        }
        int width = display.getWidth();
        int height = display.getHeight();
        Paint smooth = new Paint(Paint.FILTER_BITMAP_FLAG);

        // Below the picture the colour of its middle, for the moment in which the display has grown and the picture has not.
        SurfaceControl newColour = createLayer("colour", TILE, TILE);
        paint(newColour, Bitmap.createScaledBitmap(picture, 1, 1, true), null, new Rect(0, 0, TILE, TILE), smooth);
        SurfaceControl newPicture = createLayer("picture", width, height);
        paint(newPicture, picture, crop(picture.getWidth(), picture.getHeight(), width, height), new Rect(0, 0, width, height), smooth);

        SurfaceControl.Transaction change = new SurfaceControl.Transaction();
        change.setLayer(newColour, ABOVE_WALLPAPER).setScale(newColour, (float) EVERYWHERE / TILE, (float) EVERYWHERE / TILE).setVisibility(newColour, true);
        change.setLayer(newPicture, ABOVE_WALLPAPER + 1).setVisibility(newPicture, true);
        for (SurfaceControl old : new SurfaceControl[] {shown, colour}) {
            if (old != null) {
                change.reparent(old, null);
            }
        }
        change.apply();
        shown = newPicture;
        colour = newColour;
        size = display;
    }

    private SurfaceControl createLayer(String name, int width, int height) {
        return new SurfaceControl.Builder().setName("PixelDesktopBridge wallpaper " + name).setParent(area).setBufferSize(width, height)
                .setOpaque(true).build();
    }

    private static void paint(SurfaceControl layer, Bitmap source, Rect part, Rect target, Paint paint) {
        Surface surface = new Surface(layer);
        try {
            Canvas canvas = surface.lockCanvas(null);
            canvas.drawBitmap(source, part, target, paint);
            surface.unlockCanvasAndPost(canvas);
        } finally {
            surface.release();
        }
    }

    /** The largest part from the middle of a picture that has the shape of the display. */
    private static Rect crop(int width, int height, int displayWidth, int displayHeight) {
        double scale = Math.min((double) width / displayWidth, (double) height / displayHeight);
        int partWidth = Math.max(1, (int) Math.round(displayWidth * scale));
        int partHeight = Math.max(1, (int) Math.round(displayHeight * scale));
        int left = (width - partWidth) / 2;
        int top = (height - partHeight) / 2;
        return new Rect(left, top, left + partWidth, top + partHeight);
    }
}
