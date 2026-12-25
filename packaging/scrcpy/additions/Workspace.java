package com.genymobile.scrcpy;

import android.annotation.SuppressLint;
import android.app.ActivityOptions;
import android.app.TaskInfo;
import android.content.ComponentName;
import android.content.Intent;
import android.graphics.Rect;
import android.os.Bundle;
import android.os.IBinder;
import android.os.Looper;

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
 *   place DISPLAY TASK PACKAGE LEFT TOP RIGHT BOTTOM   -> "ok kept TASK" if Android still knew the task, or "ok opened 0" if the app was opened anew
 * </pre>
 * Anything that fails is answered with "error ...". The process ends with its input.
 */
@SuppressLint({"NewApi", "PrivateApi", "BlockedPrivateApi", "DiscouragedPrivateApi"})
public final class Workspace {

    private static final int WINDOWING_MODE_FREEFORM = 5;
    private static final int MOST_TASKS = 200;

    private final Class<?> managerClass = Class.forName("android.app.IActivityTaskManager");
    private final Object manager;

    private Workspace() throws ReflectiveOperationException {
        IBinder binder = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class).invoke(null, "activity_task");
        manager = Class.forName("android.app.IActivityTaskManager$Stub").getMethod("asInterface", IBinder.class).invoke(null, binder);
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

    private String answer(String[] request) throws ReflectiveOperationException {
        if (request.length != 8 || !request[0].equals("place")) {
            throw new IllegalArgumentException("unknown command");
        }
        int display = Integer.parseInt(request[1]);
        int task = Integer.parseInt(request[2]);
        String app = request[3];
        Rect bounds = new Rect(Integer.parseInt(request[4]), Integer.parseInt(request[5]), Integer.parseInt(request[6]), Integer.parseInt(request[7]));

        ActivityOptions options = ActivityOptions.makeBasic();
        options.setLaunchDisplayId(display);
        options.setLaunchBounds(bounds);
        ActivityOptions.class.getMethod("setLaunchWindowingMode", int.class).invoke(options, WINDOWING_MODE_FREEFORM);
        if (isStillThere(task, app)) {
            check((int) managerClass.getMethod("startActivityFromRecents", int.class, Bundle.class).invoke(manager, task, options.toBundle()));
            return "kept " + task;
        }

        Intent intent = FakeContext.get().getPackageManager().getLaunchIntentForPackage(app);
        if (intent == null) {
            throw new IllegalStateException("not installed, or cannot be opened: " + app);
        }
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        check(ServiceManager.getActivityManager().startActivity(intent, options.toBundle()));
        return "opened 0";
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

    private static void check(int result) {
        // ActivityManager.START_SUCCESS and what follows it: started, or brought to the front.
        if (result < 0 || result >= 100) {
            throw new IllegalStateException("Android did not open it: " + result);
        }
    }
}
