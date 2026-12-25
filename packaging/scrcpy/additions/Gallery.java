package com.genymobile.scrcpy;

import android.annotation.SuppressLint;
import android.content.ContentResolver;
import android.content.ContentUris;
import android.content.Context;
import android.content.IContentProvider;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.ColorSpace;
import android.graphics.ImageDecoder;
import android.net.Uri;
import android.os.Binder;
import android.os.Bundle;
import android.os.Looper;
import android.provider.MediaStore;
import android.util.Base64;

import com.genymobile.scrcpy.wrappers.ServiceManager;

import java.io.BufferedReader;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;

/**
 * Part of PixelDesktopBridge, not of scrcpy: reads the pictures of the phone's gallery, so that one can be chosen as the wallpaper of the desktop.
 * It only reads.
 * <p>
 * Standard input, one command per line:
 * <pre>
 *   list OFFSET COUNT   -> picture ID WIDTH HEIGHT NAME (in Base64), newest first, then "ok list"
 *   small ID            -> part BASE64 ..., then "ok small": a JPEG for an overview
 *   large ID            -> the same for a JPEG that fills a screen
 * </pre>
 * Anything that fails is answered with "error ...". The process ends with its input.
 */
@SuppressLint("NewApi")
public final class Gallery {

    private static final Uri PICTURES = MediaStore.Images.Media.EXTERNAL_CONTENT_URI;
    private static final int SMALL = 400;
    private static final int LARGE = 3840;
    private static final int MOST = 200;
    private static final int PART = 30 * 1024; // the computer does not accept endless lines

    /** scrcpy's own resolver does not open files. */
    private final ContentResolver resolver = new ContentResolver(FakeContext.get()) {
        @SuppressWarnings({"unused", "ProtectedMemberInFinalClass"})
        // @Override (but super-class method not visible)
        protected IContentProvider acquireProvider(Context c, String name) {
            return ServiceManager.getActivityManager().getContentProviderExternal(name, new Binder());
        }

        @SuppressWarnings("unused")
        // @Override (but super-class method not visible)
        public boolean releaseProvider(IContentProvider icp) {
            return true;
        }

        @SuppressWarnings({"unused", "ProtectedMemberInFinalClass"})
        // @Override (but super-class method not visible)
        protected IContentProvider acquireUnstableProvider(Context c, String name) {
            return acquireProvider(c, name);
        }

        @SuppressWarnings("unused")
        // @Override (but super-class method not visible)
        public boolean releaseUnstableProvider(IContentProvider icp) {
            return true;
        }

        @SuppressWarnings("unused")
        // @Override (but super-class method not visible)
        public void unstableProviderDied(IContentProvider icp) {
            // ignore
        }
    };

    private Gallery() {
    }

    public static void main(String... args) throws IOException {
        if (!new File(System.getProperty("java.class.path")).delete()) {
            System.err.println("could not delete the helper");
        }
        Looper.prepareMainLooper();
        Gallery gallery = new Gallery();
        System.out.println("ready");
        try (BufferedReader input = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.US_ASCII))) {
            String line;
            while ((line = input.readLine()) != null) {
                try {
                    gallery.answer(line.split(" "));
                } catch (Throwable e) {
                    System.out.println("error " + e.toString().replace('\n', ' '));
                }
            }
        }
        System.exit(0);
    }

    private void answer(String[] request) throws IOException {
        if (request.length == 3 && request[0].equals("list")) {
            list(Integer.parseInt(request[1]), Math.min(MOST, Integer.parseInt(request[2])));
        } else if (request.length == 2 && request[0].equals("small")) {
            send(Long.parseLong(request[1]), SMALL, 80);
        } else if (request.length == 2 && request[0].equals("large")) {
            send(Long.parseLong(request[1]), LARGE, 92);
        } else {
            throw new IllegalArgumentException("unknown command");
        }
        System.out.println("ok " + request[0]);
    }

    private void list(int offset, int count) {
        String[] columns = {MediaStore.Images.Media._ID, MediaStore.Images.Media.WIDTH, MediaStore.Images.Media.HEIGHT,
                MediaStore.Images.Media.DISPLAY_NAME};
        Bundle query = new Bundle();
        query.putStringArray(ContentResolver.QUERY_ARG_SORT_COLUMNS, new String[] {MediaStore.Images.Media.DATE_ADDED, MediaStore.Images.Media._ID});
        query.putInt(ContentResolver.QUERY_ARG_SORT_DIRECTION, ContentResolver.QUERY_SORT_DIRECTION_DESCENDING);
        query.putInt(ContentResolver.QUERY_ARG_LIMIT, count);
        query.putInt(ContentResolver.QUERY_ARG_OFFSET, offset);
        try (Cursor cursor = resolver.query(PICTURES, columns, query, null)) {
            if (cursor == null) {
                throw new IllegalStateException("the phone does not show its pictures");
            }
            while (cursor.moveToNext()) {
                String name = cursor.isNull(3) ? "" : cursor.getString(3);
                System.out.println("picture " + cursor.getLong(0) + " " + cursor.getInt(1) + " " + cursor.getInt(2) + " "
                        + Base64.encodeToString(name.getBytes(StandardCharsets.UTF_8), Base64.NO_WRAP));
            }
        }
    }

    private void send(long id, int longestSide, int quality) throws IOException {
        ImageDecoder.Source source = ImageDecoder.createSource(resolver, ContentUris.withAppendedId(PICTURES, id));
        Bitmap bitmap = ImageDecoder.decodeBitmap(source, (decoder, info, unused) -> {
            double scale = Math.min(1, (double) longestSide / Math.max(info.getSize().getWidth(), info.getSize().getHeight()));
            decoder.setTargetSize(Math.max(1, (int) (info.getSize().getWidth() * scale)), Math.max(1, (int) (info.getSize().getHeight() * scale)));
            decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
            decoder.setTargetColorSpace(ColorSpace.get(ColorSpace.Named.SRGB));
        });
        ByteArrayOutputStream jpeg = new ByteArrayOutputStream();
        bitmap.compress(Bitmap.CompressFormat.JPEG, quality, jpeg);
        bitmap.recycle();
        byte[] data = jpeg.toByteArray();
        for (int start = 0; start < data.length; start += PART) {
            System.out.println("part " + Base64.encodeToString(data, start, Math.min(PART, data.length - start), Base64.NO_WRAP));
        }
    }
}
