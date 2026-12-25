package com.example.foreign;

import android.app.Activity;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.os.Bundle;
import android.util.Log;
import android.view.Choreographer;
import android.view.View;

/**
 * Draws for as long as it is visible, or only counts when started with the extra "still". Every five seconds it logs how many
 * pictures there were and which pauses were too long.
 */
public class Pace extends Activity implements Choreographer.FrameCallback {
    private static final long PERIOD = 5_000_000_000L;
    private static final long MILLISECOND = 1_000_000L;

    private Bars bars;
    private boolean isVisible;
    private boolean isStill;
    private long begin;
    private long last;
    private long longest;
    private int count;
    private int late;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        isStill = getIntent().getBooleanExtra("still", false);
        bars = new Bars(this);
        setContentView(bars);
    }

    @Override
    protected void onStart() {
        super.onStart();
        isVisible = true;
        begin = 0;
        Choreographer.getInstance().postFrameCallback(this);
    }

    @Override
    protected void onStop() {
        super.onStop();
        isVisible = false;
    }

    @Override
    public void doFrame(long now) {
        if (!isVisible) {
            return;
        }
        long usual = (long) (1e9 / getDisplay().getRefreshRate());
        if (begin == 0) {
            begin = now;
        } else {
            long pause = now - last;
            longest = Math.max(longest, pause);
            count++;
            late += pause > usual * 3 / 2 ? 1 : 0;
        }
        last = now;
        if (now - begin >= PERIOD) {
            Log.i("Pace", "pictures " + Math.round(count * 1e10 / (now - begin)) / 10.0 + "/s, late " + late + ", longest pause "
                    + longest / MILLISECOND + " ms, display " + Math.round(getDisplay().getRefreshRate()) + " Hz");
            begin = now;
            longest = 0;
            count = 0;
            late = 0;
        }
        if (!isStill) {
            bars.invalidate();
        }
        Choreographer.getInstance().postFrameCallback(this);
    }

    private static final class Bars extends View {
        private final Paint paint = new Paint();
        private int step;

        Bars(Context context) {
            super(context);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            step++;
            canvas.drawColor(Color.WHITE);
            paint.setColor(Color.DKGRAY);
            int width = Math.max(1, getWidth());
            for (int i = 0; i < 6; i++) {
                float x = (step * 8 + i * width / 6f) % width;
                canvas.drawRect(x, 0, x + 40, getHeight(), paint);
            }
        }
    }
}
