import android.content.Context;
import android.media.AudioAttributes;
import android.media.AudioDeviceInfo;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioTrack;

/**
 * Behaves like an app during a call: tells Android so and plays a tone of 400 Hz as the voice of the other person.
 * Arguments: for how many seconds, and the kind of device that the person has chosen for the call, 0 for none.
 */
public class Call {
    public static void main(String[] args) throws Exception {
        android.os.Looper.prepareMainLooper();
        Class<?> thread = Class.forName("android.app.ActivityThread");
        Context system = (Context) thread.getMethod("getSystemContext").invoke(thread.getMethod("systemMain").invoke(null));
        Context shell = system.createPackageContext("com.android.shell", 0);
        AudioManager audio = AudioManager.class.getConstructor(Context.class).newInstance(shell);

        short[] second = new short[48000];
        for (int i = 0; i < second.length; i++) {
            second[i] = (short) (12000 * Math.sin(2 * Math.PI * 400 * i / second.length));
        }
        AudioAttributes voice = new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_VOICE_COMMUNICATION).build();
        AudioTrack track = new AudioTrack.Builder().setAudioFormat(new AudioFormat.Builder().setSampleRate(second.length)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
            .setBufferSizeInBytes(2 * second.length).setAudioAttributes(voice).build();
        audio.setMode(AudioManager.MODE_IN_COMMUNICATION);
        int kind = Integer.parseInt(args[1]);
        for (AudioDeviceInfo device : audio.getAvailableCommunicationDevices()) {
            if (device.getType() == kind) {
                System.out.println("call moved to " + kind + ": " + audio.setCommunicationDevice(device));
            }
        }
        track.play();
        for (int i = 0; i < Integer.parseInt(args[0]); i++) {
            track.write(second, 0, second.length);
            if (i == 3) {
                AudioDeviceInfo device = track.getRoutedDevice();
                System.out.println("mode " + audio.getMode() + ", call heard on " + (device == null ? "nothing" : device.getType()));
            }
        }
        audio.clearCommunicationDevice();
        audio.setMode(AudioManager.MODE_NORMAL);
        System.exit(0);
    }
}
