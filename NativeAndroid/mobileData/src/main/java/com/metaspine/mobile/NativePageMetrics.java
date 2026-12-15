package com.metaspine.mobile;

import android.graphics.Insets;
import android.os.Build;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;

/** Dimensions in design units, scaled from the usable window width. */
public final class NativePageMetrics {
    private NativePageMetrics() {}

    public static final float WIDTH = 390f;
    public static final int SIDE = 20, HEADER = 56, BUTTON = 52, BOTTOM = 28;
    public static final int FOOTER = BUTTON + BOTTOM;

    public static float scale(int width) {
        return Math.max(0, width) / WIDTH;
    }

    public static void fitSystemBars(Window window, View root) {
        if (Build.VERSION.SDK_INT < 30) return;
        window.setDecorFitsSystemWindows(false);
        root.setOnApplyWindowInsetsListener((view, insets) -> {
            // Keep the same usable height while transitioning out of immersive training.
            Insets safe = insets.getInsetsIgnoringVisibility(
                WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            view.setPadding(safe.left, safe.top, safe.right, safe.bottom);
            return insets;
        });
    }
}
