package com.example.foreign;

import android.graphics.Color;
import android.view.WindowInsets;
import android.view.WindowInsetsController;

public class Game extends Plain {
    @Override
    int color() {
        return Color.rgb(187, 222, 251);
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        WindowInsetsController bars = getWindow().getInsetsController();
        if (hasFocus && bars != null) {
            bars.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
            bars.hide(WindowInsets.Type.systemBars());
        }
    }
}
