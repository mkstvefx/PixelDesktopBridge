package com.genymobile.scrcpy;

import android.annotation.SuppressLint;
import android.app.ActivityOptions;
import android.app.TaskInfo;
import android.content.ComponentName;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Rect;
import android.os.Bundle;
import android.os.IBinder;
import android.os.Looper;
import android.util.Base64;

import com.genymobile.scrcpy.wrappers.ServiceManager;

import java.io.BufferedReader;
import java.io.File;
import java.io.IOException;
import java.io.InputStreamReader;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.nio.charset.StandardCharsets;
import java.util.List;

/**
 * Part of PixelDesktopBridge, not of scrcpy: puts apps back into the windows in which they were. It uses what Android's own overview of recent apps
 * uses, so an app gets back the state that it has saved with Android, also after a restart of the phone. It never looks into an app.
 * <p>
 * Standard input, one command per line:
 * <pre>
 *   place DISPLAY TASK PACKAGE MODE LEFT TOP RIGHT BOTTOM   -> name NAME (in Base64), then "ok kept" if Android still knew the task, or "ok opened"
 *                                                              if the app was opened anew. MODE is 1 for fullscreen and 5 for a window
 *   close TASK PACKAGE                                      -> "ok closed", like swiping the app away in the overview
 *   settle                                                  -> "ok settled" when Android has finished moving windows, or "ok moving" if it takes too long
 * </pre>
 * Anything that fails is answered with "error ...". The process ends with its input.
 */
@SuppressLint({"NewApi", "PrivateApi", "BlockedPrivateApi", "DiscouragedPrivateApi"})
public final class Workspace {

    private static final int WINDOWING_MODE_FULLSCREEN = 1;
    private static final int MOST_TASKS = 200;
    private static final long SETTLE_MS = 12_000;
    private static final long PAUSE_MS = 250;
    private static final long AT_ONCE_MS = 100;

    private final Class<?> managerClass = Class.forName("android.app.IActivityTaskManager");
    private final Object manager;
    private final Object windows;

    private Workspace() throws ReflectiveOperationException {
        manager = getService("activity_task", "android.app.IActivityTaskManager");
        windows = getService("window", "android.view.IWindowManager");
    }

    private static Object getService(String name, String type) throws ReflectiveOperationException {
        IBinder binder = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, name);
        return Class.forName(type + "$Stub").getMethod("asInterface", IBinder.class).invoke(null, binder);
    }

    public static void main(String... args) throws IOException, ReflectiveOperationException {
        if (!new File(System.getProperty("java.class.path")).delete()) {
            System.err.println("could not delete the helper");
        }
        Looper.prepareMainLooper();
        Workspace workspace = new Workspace();
        System.out.println("ready");
        try (BufferedReader input = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.US_ASCII))) {
            String line;
            while ((line = input.readLine()) != null) {
                try {
                    System.out.println("ok " + workspace.answer(line.split(" ")));
                } catch (Throwable e) {
                    Throwable reason = e instanceof InvocationTargetException && e.getCause() != null ? e.getCause() : e;
                    System.out.println("error " + reason.toString().replace('\n', ' '));
                }
            }
        }
        System.exit(0);
    }

    private String answer(String[] request) throws ReflectiveOperationException, InterruptedException {
        if (request.length == 1 && request[0].equals("settle")) {
            return settle();
        }
        if (request.length == 3 && request[0].equals("close")) {
            int closing = Integer.parseInt(request[1]);
            if (isStillThere(closing, request[2])) {
                managerClass.getMethod("removeTask", int.class).invoke(manager, closing);
            }
            return "closed";
        }
        if (request.length != 9 || !request[0].equals("place")) {
            throw new IllegalArgumentException("unknown command");
        }
        int display = Integer.parseInt(request[1]);
        int task = Integer.parseInt(request[2]);
        String app = request[3];
        int mode = Integer.parseInt(request[4]);
        Rect bounds = new Rect(Integer.parseInt(request[5]), Integer.parseInt(request[6]), Integer.parseInt(request[7]), Integer.parseInt(request[8]));
        tellName(app);

        ActivityOptions options = ActivityOptions.makeBasic();
        options.setLaunchDisplayId(display);
        if (mode != WINDOWING_MODE_FULLSCREEN) {
            options.setLaunchBounds(bounds);
        }
        ActivityOptions.class.getMethod("setLaunchWindowingMode", int.class).invoke(options, mode);
        if (isStillThere(task, app)) {
            int result = (int) managerClass.getMethod("startActivityFromRecents", int.class, Bundle.class).invoke(manager, task, options.toBundle());
            if (isOpen(result)) {
                return "kept";
            }
        }

        Intent intent = FakeContext.get().getPackageManager().getLaunchIntentForPackage(app);
        if (intent == null) {
            throw new IllegalStateException("cannot be opened: " + app);
        }
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        int result = ServiceManager.getActivityManager().startActivity(intent, options.toBundle());
        if (!isOpen(result)) {
            throw new IllegalStateException("Android did not open it: " + result);
        }
        return "opened";
    }

    /**
     * Waits like Android's own tests do, until no window is being opened, moved or closed. Android 17 can leave windows invisible if it is asked to
     * show the next one while it is still busy with others. One movement can cause another, so it has to be quiet twice.
     */
    private String settle() throws ReflectiveOperationException, InterruptedException {
        long since = System.nanoTime();
        waitForAnimations();
        while (millisSince(since) < SETTLE_MS) {
            Thread.sleep(PAUSE_MS);
            long asked = System.nanoTime();
            waitForAnimations();
            if (millisSince(asked) < AT_ONCE_MS) {
                return "settled";
            }
        }
        return "moving";
    }

    /** Returns at once if nothing moves, and after 5 seconds at the latest. */
    private void waitForAnimations() throws ReflectiveOperationException {
        Class.forName("android.view.IWindowManager").getMethod("syncInputTransactions", boolean.class).invoke(windows, true);
    }

    private static long millisSince(long time) {
        return (System.nanoTime() - time) / 1_000_000;
    }

    private static void tellName(String app) {
        PackageManager packages = FakeContext.get().getPackageManager();
        try {
            String name = packages.getApplicationLabel(packages.getApplicationInfo(app, 0)).toString();
            System.out.println("name " + Base64.encodeToString(name.getBytes(StandardCharsets.UTF_8), Base64.NO_WRAP));
        } catch (PackageManager.NameNotFoundException e) {
            throw new IllegalStateException("not installed: " + app);
        }
    }

    /** Numbers of tasks can be used again, so the app has to be the same. */
    private boolean isStillThere(int task, String app) throws ReflectiveOperationException {
        Method getRecentTasks = managerClass.getMethod("getRecentTasks", int.class, int.class, int.class);
        Object slice = getRecentTasks.invoke(manager, MOST_TASKS, 0, 0);
        List<?> tasks = (List<?>) slice.getClass().getMethod("getList").invoke(slice);
        for (Object item : tasks) {
            TaskInfo info = (TaskInfo) item;
            int id = (int) info.getClass().getField("persistentId").get(info);
            ComponentName component = info.baseActivity != null ? info.baseActivity : info.baseIntent.getComponent();
            if (id == task) {
                return component != null && component.getPackageName().equals(app);
            }
        }
        return false;
    }

    private static boolean isOpen(int result) {
        return result >= 0 && result < 100; // ActivityManager.START_SUCCESS and what follows it: started, or brought to the front
    }
}
