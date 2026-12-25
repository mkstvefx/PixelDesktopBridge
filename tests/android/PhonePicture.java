import android.app.WallpaperManager;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Color;
import java.io.FileOutputStream;

/**
 * Behaves like the person with the phone: "save FILE R G B" takes a picture of one colour, "phone R G B" makes one the wallpaper of the phone.
 * Only the tests do the latter. The application never calls WallpaperManager.
 */
public class PhonePicture {
    public static void main(String[] args) throws Exception {
        boolean saves = args[0].equals("save");
        int first = saves ? 2 : 1;
        Bitmap bitmap = Bitmap.createBitmap(3000, 2000, Bitmap.Config.ARGB_8888);
        bitmap.eraseColor(Color.rgb(Integer.parseInt(args[first]), Integer.parseInt(args[first + 1]), Integer.parseInt(args[first + 2])));
        if (saves) {
            try (FileOutputStream file = new FileOutputStream(args[1])) {
                bitmap.compress(args[1].endsWith("png") ? Bitmap.CompressFormat.PNG : Bitmap.CompressFormat.JPEG, 90, file);
            }
        } else {
            android.os.Looper.prepareMainLooper();
            Class<?> thread = Class.forName("android.app.ActivityThread");
            Context system = (Context) thread.getMethod("getSystemContext").invoke(thread.getMethod("systemMain").invoke(null));
            Context shell = system.createPackageContext("com.android.shell", 0);
            WallpaperManager.getInstance(shell).setBitmap(bitmap);
        }
        System.exit(0);
    }
}
