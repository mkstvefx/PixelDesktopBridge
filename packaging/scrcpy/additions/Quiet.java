package com.genymobile.scrcpy;

import android.annotation.SuppressLint;
import android.os.IBinder;

import java.lang.reflect.Method;

/**
 * Part of PixelDesktopBridge, not of scrcpy: waits like Android's own tests do, until no window is being opened, moved or closed. While Android is
 * still busy with that, a second change can get lost and leave windows invisible.
 */
@SuppressLint({"PrivateApi", "DiscouragedPrivateApi"})
final class Quiet {

    private static final long LONGEST_MS = 12_000;
    private static final long PAUSE_MS = 250;
    private static final long AT_ONCE_MS = 100;

    private Quiet() {
        // not instantiable
    }

    /** One movement can cause another, so it has to be quiet twice. Returns false if that takes too long. */
    static boolean await() throws ReflectiveOperationException, InterruptedException {
        IBinder binder = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, "window");
        Object windows = Class.forName("android.view.IWindowManager$Stub").getMethod("asInterface", IBinder.class).invoke(null, binder);
        // Returns at once if nothing moves, and after 5 seconds at the latest.
        Method wait = Class.forName("android.view.IWindowManager").getMethod("syncInputTransactions", boolean.class);
        long since = System.nanoTime();
        wait.invoke(windows, true);
        while (millisSince(since) < LONGEST_MS) {
            Thread.sleep(PAUSE_MS);
            long asked = System.nanoTime();
            wait.invoke(windows, true);
            if (millisSince(asked) < AT_ONCE_MS) {
                return true;
            }
        }
        return false;
    }

    private static long millisSince(long time) {
        return (System.nanoTime() - time) / 1_000_000;
    }
}
