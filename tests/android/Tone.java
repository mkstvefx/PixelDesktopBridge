import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;

/** Plays a tone of 1000 Hz on the phone. Argument: for how many seconds. */
public class Tone {
    public static void main(String[] args) {
        android.os.Looper.prepareMainLooper();
        short[] second = new short[48000];
        for (int i = 0; i < second.length; i++) {
            second[i] = (short) (12000 * Math.sin(2 * Math.PI * 1000 * i / second.length));
        }
        AudioFormat format = new AudioFormat.Builder().setSampleRate(second.length)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build();
        AudioTrack track = new AudioTrack.Builder().setAudioFormat(format).setBufferSizeInBytes(2 * second.length)
            .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).build()).build();
        track.play();
        for (int i = 0; i < Integer.parseInt(args[0]); i++) {
            System.out.println("samples accepted by Android: " + track.write(second, 0, second.length));
            android.media.AudioDeviceInfo device = track.getRoutedDevice();
            System.out.println("tone heard on " + (device == null ? "nothing" : device.getType()));
        }
        System.exit(0);
    }
}
