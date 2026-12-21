package com.bee.dark;

import android.content.Context;
import android.content.res.Resources;
import android.graphics.drawable.GradientDrawable;
import android.util.DisplayMetrics;
import android.view.View;
import android.view.ViewGroup;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.ImageView;

import java.lang.ref.WeakReference;

/**
 * Main-page hero: the transparent full-body illustration becomes the page
 * background (spanning top bar -> node-selection divider), its head sits in the
 * empty band between the top tabs and the power switch. A vertical gradient
 * scrim keeps the foreground controls readable over the lower part of the art.
 */
public final class BeeArt {

    private static WeakReference<ImageView> sHero = new WeakReference<ImageView>(null);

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
                Resources res = ctx.getResources();
                DisplayMetrics dm = res.getDisplayMetrics();
                int w = dm.widthPixels;
                int h = dm.heightPixels;

                int id = res.getIdentifier("bee_bg", "drawable", ctx.getPackageName());
                iv.setBackgroundResource(0);
                if (id != 0) {
                    iv.setImageResource(id);
                } else {
                    iv.setImageResource(0);
                }
                iv.setScaleType(ImageView.ScaleType.CENTER_CROP);
                iv.setPadding(0, 0, 0, 0);
                if (lp != null) {
                    lp.width = w;
                    lp.height = (int) (h * 0.735f);
                    if (lp instanceof FrameLayout.LayoutParams) {
                        FrameLayout.LayoutParams flp = (FrameLayout.LayoutParams) lp;
                        flp.leftMargin = 0;
                        flp.topMargin = (int) (h * 0.085f);
                        flp.gravity = -1;
                    }
                }
                parent.addView(v, lp);

                // gradient scrim: art stays vivid around the head, fades behind controls
                try {
                    int[] colors;
                    if (BeeTheme.isNight()) {
                        colors = new int[]{0x00080E20, 0x00080E20, 0x1F080E20, 0x85080E20, 0xC8080E20, 0xDC080E20, 0xE6080E20};
                    } else {
                        colors = new int[]{0x00FEFEFE, 0x00FEFEFE, 0x1AFEFEFE, 0x70FEFEFE, 0xB0FEFEFE, 0xC8FEFEFE, 0xD8FEFEFE};
                    }
                    float[] stops = new float[]{0f, 0.30f, 0.38f, 0.48f, 0.58f, 0.75f, 1f};
                    GradientDrawable gd = new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, colors);
                    if (android.os.Build.VERSION.SDK_INT >= 24) {
                        gd.setColors(colors, stops);
                    }
                    View scrim = new View(ctx);
                    scrim.setBackgroundDrawable(gd);
                    parent.addView(scrim, new FrameLayout.LayoutParams(w, h));
                } catch (Throwable t) {
                    // scrim optional
                }

                // initial state for the entrance animation (started from onResume)
                sHero = new WeakReference<ImageView>(iv);
                iv.setAlpha(0f);
                iv.setTranslationY(h * 0.045f);
                iv.setScaleX(0.97f);
                iv.setScaleY(0.97f);
                return;
            }
        } catch (Throwable t) {
            // fall through
        }
        parent.addView(v, lp);
    }

    /** Entrance animation, replayed whenever the home activity resumes. */
    public static void animateHero() {
        try {
            ImageView iv = sHero != null ? sHero.get() : null;
            if (iv == null) {
                return;
            }
            iv.animate().cancel();
            float h = iv.getResources().getDisplayMetrics().heightPixels;
            iv.setAlpha(0f);
            iv.setTranslationY(h * 0.048f);
            iv.setScaleX(0.965f);
            iv.setScaleY(0.965f);
            iv.animate()
                    .alpha(1f)
                    .translationY(0f)
                    .scaleX(1f)
                    .scaleY(1f)
                    .setStartDelay(60L)
                    .setDuration(680L)
                    .setInterpolator(new DecelerateInterpolator(1.7f))
                    .start();
        } catch (Throwable t) {
            // ignore
        }
    }
}
