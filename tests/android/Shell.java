import android.annotation.SuppressLint;
import android.content.AttributionSource;
import android.content.Context;
import android.content.ContextWrapper;

/** What a test needs to talk to Android as an app. This one goes by the name of the shell, because Android checks that names are true. */
@SuppressLint("NewApi")
public class Shell extends ContextWrapper {
    private static final String NAME = "com.android.shell";

    private Shell(Context system) {
        super(system);
    }

    static Context context() throws ReflectiveOperationException {
        if (android.os.Looper.getMainLooper() == null) {
            android.os.Looper.prepareMainLooper();
        }
        Class<?> thread = Class.forName("android.app.ActivityThread");
        return new Shell((Context) thread.getMethod("getSystemContext").invoke(thread.getMethod("systemMain").invoke(null)));
    }

    /** One of Android's managers that has been told who asks. */
    static <T> T manager(Class<T> type) throws ReflectiveOperationException {
        Context shell = context();
        T manager = shell.getSystemService(type);
        for (java.lang.reflect.Field field : type.getDeclaredFields()) {
            if (field.getType() == Context.class && !java.lang.reflect.Modifier.isStatic(field.getModifiers())) {
                field.setAccessible(true);
                field.set(manager, shell);
            }
        }
        return manager;
    }

    /** Android ends a process with an error without a word. */
    interface Work {
        void run() throws Throwable;
    }

    static void run(Work work) {
        try {
            work.run();
        } catch (Throwable e) {
            Throwable cause = e;
            while (cause.getCause() != null) {
                cause = cause.getCause();
            }
            System.out.println("failed: " + cause + " at " + cause.getStackTrace()[0]);
            System.exit(1);
        }
        System.exit(0);
    }

    @Override public String getPackageName() {
        return NAME;
    }

    @Override public String getOpPackageName() {
        return NAME;
    }

    @Override public AttributionSource getAttributionSource() {
        return new AttributionSource.Builder(2000).setPackageName(NAME).build();
    }

    @Override public Context getApplicationContext() {
        return this;
    }
}
