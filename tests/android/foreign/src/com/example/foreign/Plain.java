package com.example.foreign;

import android.app.Activity;
import android.graphics.Color;
import android.os.Bundle;
import android.util.Log;
import android.view.Gravity;
import android.view.MotionEvent;
import android.widget.TextView;

/** Says how large it is. Everything that Android leaves to the app arrives here and is written to the log. */
public class Plain extends Activity {
    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        TextView text = new TextView(this);
        text.setGravity(Gravity.CENTER);
        text.setTextSize(24);
        text.setBackgroundColor(color());
        text.addOnLayoutChangeListener((view, left, top, right, bottom, a, b, c, d) ->
                text.post(() -> text.setText(getClass().getSimpleName() + "\n" + (right - left) + " x " + (bottom - top))));
        setContentView(text);
    }

    int color() {
        return Color.rgb(255, 224, 178);
    }

    @Override
    public boolean dispatchTouchEvent(MotionEvent event) {
        if (event.getActionMasked() != MotionEvent.ACTION_MOVE) {
            Log.i("Foreign", getClass().getSimpleName() + " got " + MotionEvent.actionToString(event.getAction())
                    + " at " + (int) event.getX() + "," + (int) event.getY());
        }
        return super.dispatchTouchEvent(event);
    }
}
