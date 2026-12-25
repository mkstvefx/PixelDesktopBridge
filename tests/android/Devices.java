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
            int kind = Integer.decode(args[0]);
            int state = Boolean.parseBoolean(args[1]) ? 1 : 0;
            try {
                System.out.println(isBluetooth(kind) ? connectBluetooth(kind, state) : plugIn(kind, state));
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

    private static boolean isBluetooth(int kind) {
        return kind == 0x80 || kind == 0x100 || kind == 0x20000000 || kind == 0x20000001;
    }

    private static Object describe(int kind, String address) throws Exception {
        return Class.forName("android.media.AudioDeviceAttributes").getConstructor(int.class, String.class, String.class)
            .newInstance(kind, address, "probe");
    }

    /** What Android itself calls when something is plugged in. */
    private static String plugIn(int kind, int state) throws Exception {
        java.lang.reflect.Method getService = AudioManager.class.getDeclaredMethod("getService");
        getService.setAccessible(true);
        Object device = describe(kind, "");
        Class.forName("android.media.IAudioService").getMethod("setWiredDeviceConnectionState", device.getClass(), int.class, String.class)
            .invoke(getService.invoke(null), device, state, "com.android.shell");
        return "plugged " + (state == 1 ? "in" : "out");
    }

    /** The last step of what Android does when Bluetooth connects; the ones before need a real device. */
    private static String connectBluetooth(int kind, int state) throws Exception {
        Object device = describe(kind, "00:11:22:33:44:55");
        for (java.lang.reflect.Method method : Class.forName("android.media.AudioSystem").getDeclaredMethods()) {
            Class<?>[] types = method.getParameterTypes();
            if (method.getName().equals("setDeviceConnectionState") && types.length >= 3 && types[0] == device.getClass()) {
                method.setAccessible(true);
                return "Bluetooth: " + (types.length == 3 ? method.invoke(null, device, state, 0) : method.invoke(null, device, state, 0, false));
            }
        }
        return "Bluetooth: no way to tell Android";
    }
}
