package com.bee.dark;

import android.app.Activity;
import android.content.Context;
import android.content.res.Resources;
import android.graphics.drawable.GradientDrawable;
import android.util.DisplayMetrics;
import android.view.View;
import android.view.Gravity;
import android.view.ViewGroup;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.TextView;

import java.lang.ref.WeakReference;

/**
 * Main-page hero: the transparent full-body illustration becomes the page
 * background (spanning top bar -> node-selection divider); its head sits in the
 * empty band between the top tabs and the power switch. No scrim is drawn: the
 * toggle is shrunk and tucked into the bottom-right corner of the art instead.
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

    private static View fieldView(Object target, String name) {
        try {
            java.lang.reflect.Field f = target.getClass().getDeclaredField(name);
            f.setAccessible(true);
            Object v = f.get(target);
            return v instanceof View ? (View) v : null;
        } catch (Throwable t) {
            return null;
        }
    }

    private static boolean hideByText(View v, String text) {
        if (v == null) {
            return false;
        }
        if (v instanceof TextView) {
            CharSequence cs = ((TextView) v).getText();
            if (cs != null && text.equals(cs.toString())) {
                v.setVisibility(View.GONE);
                return true;
            }
        }
        if (v instanceof ViewGroup) {
            ViewGroup g = (ViewGroup) v;
            boolean any = false;
            for (int i = 0; i < g.getChildCount(); i++) {
                if (hideByText(g.getChildAt(i), text)) {
                    any = true;
                }
            }
            return any;
        }
        return false;
    }

    /**
     * Home page layout tweak (after MainActivity.layout_init):
     *  - hide the connection status lines and the "free forever" banner so the
     *    illustration keeps its space;
     *  - shrink the power toggle and tuck it into the bottom-right corner of the
     *    art area; the VIP expiry label sits just underneath it.
     */
    public static void tuneHome(Activity act) {
        try {
            if (act == null) {
                return;
            }
            Resources res = act.getResources();
            DisplayMetrics dm = res.getDisplayMetrics();
            int w = dm.widthPixels;
            int h = dm.heightPixels;
            View root = act.findViewById(res.getIdentifier("tab_main_bg", "id", act.getPackageName()));

            View cs = fieldView(act, "conn_status");
            if (cs != null) {
                cs.setVisibility(View.GONE);
            }
            View cst = fieldView(act, "conn_status_tip");
            if (cst != null) {
                cst.setVisibility(View.GONE);
            }
            if (root != null) {
                hideByText(root, "\u9886\u6c38\u4e45\u514d\u8d39");
            }

            View fab = fieldView(act, "fab");
            if (fab != null) {
                int tw = (int) (w * 0.30f);
                int th = (int) (w * 0.15f);
                FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(tw, th);
                lp.leftMargin = (int) (w * 0.655f);
                lp.topMargin = (int) (h * 0.665f);
                lp.gravity = Gravity.LEFT | Gravity.TOP;
                fab.setLayoutParams(lp);
            }

            View et = fieldView(act, "expiretimeLabel");
            if (et != null) {
                FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(
                        (int) (w * 0.40f), (int) (h * 0.050f));
                lp.leftMargin = (int) (w * 0.605f);
                lp.topMargin = (int) (h * 0.742f);
                lp.gravity = Gravity.LEFT | Gravity.TOP;
                et.setLayoutParams(lp);
            }
        } catch (Throwable t) {
            // layout tweak is best effort
        }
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
