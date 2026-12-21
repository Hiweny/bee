package com.bee.dark;

import android.content.Context;
import android.graphics.drawable.Drawable;
import android.util.DisplayMetrics;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.ImageView;

/**
 * Replaces the main-page bee logo image with the full-body character artwork
 * (drawable/bee_bg.png in light mode, drawable-night/bee_bg.png in dark mode),
 * centred above the power switch so her body takes the old logo's spot.
 */
public final class BeeArt {

    private BeeArt() {
    }

    public static void placeHero(View v, ViewGroup.LayoutParams lp, FrameLayout parent) {
        if (parent == null) {
            return;
        }
        try {
            if (v instanceof ImageView) {
                ImageView iv = (ImageView) v;
                Context ctx = iv.getContext();
                int id = ctx.getResources().getIdentifier("bee_bg", "drawable", ctx.getPackageName());
                iv.setBackgroundResource(0);
                if (id != 0) {
                    iv.setImageResource(id);
                    iv.setScaleType(ImageView.ScaleType.FIT_CENTER);
                } else {
                    iv.setImageResource(0);
                }
                iv.setPadding(0, 0, 0, 0);
                DisplayMetrics dm = ctx.getResources().getDisplayMetrics();
                int sh = dm.heightPixels;
                if (lp != null) {
                    lp.width = ViewGroup.LayoutParams.MATCH_PARENT;
                    lp.height = (int) (sh * 0.225f);
                    if (lp instanceof FrameLayout.LayoutParams) {
                        FrameLayout.LayoutParams flp = (FrameLayout.LayoutParams) lp;
                        flp.leftMargin = 0;
                        flp.topMargin = (int) (sh * 0.125f);
                        flp.gravity = -1; // default top|start
                    }
                }
            }
        } catch (Throwable t) {
            // fall through: add the view as-is
        }
        parent.addView(v, lp);
    }
}
