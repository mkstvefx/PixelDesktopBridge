import android.media.AudioDeviceInfo;
import android.media.AudioManager;

/**
 * Pretends to Android that headphones are connected to the phone, or no longer, and lists what it can play sound on.
 * Arguments: Android's number for the kind of device, and true or false; or none.
 */
public class Devices {
    public static void main(String[] args) throws Exception {
        android.os.Looper.prepareMainLooper();
        if (args.length == 2) {
            Class<?> attributes = Class.forName("android.media.AudioDeviceAttributes");
            Object device = attributes.getConstructor(int.class, String.class, String.class).newInstance(Integer.decode(args[0]), "", "probe");
            java.lang.reflect.Method getService = AudioManager.class.getDeclaredMethod("getService");
            getService.setAccessible(true);
            try {
                Class.forName("android.media.IAudioService").getMethod("setTestDeviceConnectionState", attributes, boolean.class)
                    .invoke(getService.invoke(null), device, Boolean.valueOf(args[1]));
            } catch (java.lang.reflect.InvocationTargetException e) {
                System.out.println("Android refuses: " + e.getCause());
            }
            Thread.sleep(1500);
        }
        StringBuilder text = new StringBuilder("connected:");
        Object devices = AudioManager.class.getMethod("getDevicesStatic", int.class).invoke(null, AudioManager.GET_DEVICES_OUTPUTS);
        for (AudioDeviceInfo device : (AudioDeviceInfo[]) devices) {
            text.append(' ').append(device.getType());
        }
        System.out.println(text);
        System.exit(0);
    }
}
