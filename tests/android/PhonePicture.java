import android.app.WallpaperManager;
import android.graphics.Bitmap;
import android.graphics.Color;
import java.io.FileOutputStream;

/**
 * Behaves like the person with the phone: "save FILE R G B" takes a picture of one colour, "phone R G B" makes one the wallpaper of the phone.
 * Only the tests do the latter. The application never calls WallpaperManager.
 */
public class PhonePicture {
    public static void main(String[] args) {
        Shell.run(() -> picture(args));
    }

    private static void picture(String[] args) throws Exception {
        boolean saves = args[0].equals("save");
        int first = saves ? 2 : 1;
        Bitmap bitmap = Bitmap.createBitmap(3000, 2000, Bitmap.Config.ARGB_8888);
        bitmap.eraseColor(Color.rgb(Integer.parseInt(args[first]), Integer.parseInt(args[first + 1]), Integer.parseInt(args[first + 2])));
        if (saves) {
            try (FileOutputStream file = new FileOutputStream(args[1])) {
                bitmap.compress(args[1].endsWith("png") ? Bitmap.CompressFormat.PNG : Bitmap.CompressFormat.JPEG, 90, file);
            }
        } else {
            Shell.manager(WallpaperManager.class).setBitmap(bitmap);
        }
    }
}
