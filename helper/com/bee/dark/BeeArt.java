package com.bee.dark;

import android.app.Activity;
import android.content.Context;
import android.content.res.Resources;
import android.graphics.Color;
import android.util.DisplayMetrics;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.TextView;

import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;

/**
 * Home-page visuals.
 *
 * Phone layout: transparent full-body illustration spans the page between the
 * top tabs and the node selector; the toggle sits bottom-right of the art.
 *
 * Tablet layouts (portrait AND landscape) are full-screen, never letterboxed:
 * the top tabs are redistributed across the width, the illustration is scaled
 * to the available height and placed beside the toggle, and the bottom node
 * panel spans the full width.
 */
public final class BeeArt {

    private static WeakReference<ImageView> sHero = new WeakReference<ImageView>(null);
    private static final float ART_ASPECT = 0.75f;

    private BeeArt() {
    }

    private static int dp(float density, float v) {
        return Math.round(v * density);
    }

    private static void setLp(View v, int w, int h, int left, int top, int gravity) {
        if (v == null) {
            return;
        }
        ViewGroup.LayoutParams lp = v.getLayoutParams();
        if (lp == null) {
            return;
        }
        lp.width = w;
        lp.height = h;
        if (lp instanceof ViewGroup.MarginLayoutParams) {
            ViewGroup.MarginLayoutParams m = (ViewGroup.MarginLayoutParams) lp;
            m.leftMargin = left;
            m.topMargin = top;
            m.rightMargin = 0;
            m.bottomMargin = 0;
        }
        if (lp instanceof FrameLayout.LayoutParams) {
            ((FrameLayout.LayoutParams) lp).gravity = gravity;
        }
        v.setLayoutParams(lp);
    }

    private static void setLpBottom(View v, int w, int h, int left, int bottom, int gravity) {
        if (v == null) {
            return;
        }
        ViewGroup.LayoutParams lp = v.getLayoutParams();
        if (lp == null) {
            return;
        }
        lp.width = w;
        lp.height = h;
        if (lp instanceof ViewGroup.MarginLayoutParams) {
            ViewGroup.MarginLayoutParams m = (ViewGroup.MarginLayoutParams) lp;
            m.leftMargin = left;
            m.rightMargin = 0;
            m.topMargin = 0;
            m.bottomMargin = bottom;
        }
        if (lp instanceof FrameLayout.LayoutParams) {
            ((FrameLayout.LayoutParams) lp).gravity = gravity;
        }
        v.setLayoutParams(lp);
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

    /* ---------------------------------------------------------------- */
    /* hero placement (called from the patched layout_init addView)      */
    /* ---------------------------------------------------------------- */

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
                iv.setImageResource(id != 0 ? id : 0);
                iv.setScaleType(ImageView.ScaleType.CENTER_CROP);
                iv.setPadding(0, 0, 0, 0);
                if (lp != null) {
                    lp.width = w;
                    lp.height = (int) (h * 0.735f);
                    if (lp instanceof FrameLayout.LayoutParams) {
                        FrameLayout.LayoutParams flp = (FrameLayout.LayoutParams) lp;
                        flp.leftMargin = 0;
                        flp.topMargin = (int) (h * 0.085f);
                        flp.gravity = Gravity.LEFT | Gravity.TOP;
                    }
                }
                parent.addView(v, lp);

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
            iv.setTranslationY(h * 0.045f);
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

    /* ---------------------------------------------------------------- */
    /* responsive home layout (phone / tablet portrait / tablet landscape) */
    /* ---------------------------------------------------------------- */

    public static void tuneHome(Activity act) {
        try {
            if (act == null || act.getWindow() == null) {
                return;
            }
            Resources res = act.getResources();
            DisplayMetrics dm = res.getDisplayMetrics();
            int w = dm.widthPixels;
            int h = dm.heightPixels;
            float d = dm.density;
            if (w <= 0 || h <= 0 || d <= 0f) {
                return;
            }

            View tab = fieldView(act, "tab_main_bg");

            // always hide the banners removed in v5
            View cs = fieldView(act, "conn_status");
            if (cs != null) {
                cs.setVisibility(View.GONE);
            }
            View cst = fieldView(act, "conn_status_tip");
            if (cst != null) {
                cst.setVisibility(View.GONE);
            }
            if (tab != null) {
                hideByText(tab, "\u9886\u6c38\u4e45\u514d\u8d39");
                hideVerticalRule(tab, d);
            }

            float minDp = Math.min(w, h) / d;
            boolean landscape = w > h;
            boolean tablet = landscape ? (minDp >= 480f) : (w / d >= 600f);

            if (!tablet) {
                // exact phone behaviour from v5
                View fab = fieldView(act, "fab");
                if (fab != null) {
                    int swW = (int) (w * 0.30f);
                    int swH = (int) (w * 0.15f);
                    setLp(fab, swW, swH, (int) (w * 0.655f), (int) (h * 0.665f), Gravity.LEFT | Gravity.TOP);
                }
                View et = fieldView(act, "expiretimeLabel");
                if (et != null) {
                    setLp(et, (int) (w * 0.40f), (int) (h * 0.050f),
                            (int) (w * 0.605f), (int) (h * 0.742f), Gravity.LEFT | Gravity.TOP);
                }
                return;
            }

            tuneTopButtons(act, w, h, d, landscape);
            tuneHero(w, h, d, landscape);
            tuneFabAndExpiry(act, w, h, d, landscape);
            tuneBottomBar(act, tab, w, h, d, landscape);
        } catch (Throwable t) {
            // layout tweak is strictly best effort
        }
    }

    private static void tuneTopButtons(Activity act, int w, int h, float d, boolean landscape) {
        try {
            View decor = act.getWindow().getDecorView();
            if (!(decor instanceof ViewGroup)) {
                return;
            }
            View root = ((ViewGroup) decor).findViewById(android.R.id.content);
            if (!(root instanceof ViewGroup)) {
                return;
            }
            ViewGroup content = (ViewGroup) root;
            List<View> buttons = new ArrayList<View>();
            for (int i = 0; i < content.getChildCount(); i++) {
                View c = content.getChildAt(i);
                if (!(c instanceof FrameLayout)) {
                    continue;
                }
                if (((ViewGroup) c).getChildCount() < 1 || ((ViewGroup) c).getChildCount() > 2) {
                    continue;
                }
                ViewGroup.LayoutParams lp = c.getLayoutParams();
                if (!(lp instanceof FrameLayout.LayoutParams)) {
                    continue;
                }
                FrameLayout.LayoutParams flp = (FrameLayout.LayoutParams) lp;
                if (flp.width > 0 && flp.width == flp.height && flp.width < w * 0.45f) {
                    buttons.add(c);
                }
            }
            if (buttons.size() != 4) {
                return;
            }
            java.util.Collections.sort(buttons, new Comparator<View>() {
                public int compare(View a, View b) {
                    ViewGroup.LayoutParams la = a.getLayoutParams();
                    ViewGroup.LayoutParams lb = b.getLayoutParams();
                    int ma = la instanceof ViewGroup.MarginLayoutParams
                            ? ((ViewGroup.MarginLayoutParams) la).leftMargin : 0;
                    int mb = lb instanceof ViewGroup.MarginLayoutParams
                            ? ((ViewGroup.MarginLayoutParams) lb).leftMargin : 0;
                    return ma - mb;
                }
            });
            int size = dp(d, landscape ? 58 : 60);
            float[] centers = landscape
                    ? new float[]{0.14f, 0.38f, 0.62f, 0.86f}
                    : new float[]{0.12f, 0.52f, 0.70f, 0.88f};
            int top = (int) (h * (landscape ? 0.048f : 0.055f));
            for (int i = 0; i < 4; i++) {
                View btn = buttons.get(i);
                int left = Math.round(centers[i] * w - size / 2f);
                setLp(btn, size, size, left, top, Gravity.LEFT | Gravity.TOP);
                if (btn instanceof ViewGroup) {
                    ViewGroup g = (ViewGroup) btn;
                    for (int j = 0; j < g.getChildCount(); j++) {
                        View child = g.getChildAt(j);
                        setLp(child, size, size, 0, 0, Gravity.LEFT | Gravity.TOP);
                    }
                }
            }
        } catch (Throwable t) {
            // ignore
        }
    }

    private static void tuneHero(int w, int h, float d, boolean landscape) {
        try {
            ImageView hero = sHero != null ? sHero.get() : null;
            if (hero == null) {
                return;
            }
            float barTop = 0.85f * h;
            float top = (landscape ? 0.10f : 0.095f) * h;
            float avail = barTop - top - dp(d, 14);
            float boxH = avail * 0.98f;
            float boxW = boxH * ART_ASPECT;
            float maxW = landscape ? w * 0.52f : w * 0.88f;
            if (boxW > maxW) {
                boxW = maxW;
                boxH = boxW / ART_ASPECT;
            }
            float centerX = landscape ? w * 0.52f : w * 0.50f;
            hero.setScaleType(ImageView.ScaleType.FIT_CENTER);
            hero.setPadding(0, 0, 0, 0);
            setLp(hero, Math.round(boxW), Math.round(boxH),
                    Math.round(centerX - boxW / 2f), Math.round(top),
                    Gravity.LEFT | Gravity.TOP);
        } catch (Throwable t) {
            // ignore
        }
    }

    private static void tuneFabAndExpiry(Activity act, int w, int h, float d, boolean landscape) {
        try {
            View fab = fieldView(act, "fab");
            View et = fieldView(act, "expiretimeLabel");
            float barTop = 0.85f * h;
            int labH = dp(d, 38);
            int swW;
            int swH;
            int swL;
            int swT;
            int labW;
            int labL;
            int labT;
            if (landscape) {
                swW = (int) Math.min(w * 0.30f, h * 0.23f);
                if (swW < dp(d, 140)) {
                    swW = dp(d, 140);
                }
                swH = swW / 2;
                labW = swW + dp(d, 60);
                labT = (int) (barTop - dp(d, 44) - labH);
                swT = labT - dp(d, 12) - swH;
                swL = w - (int) (w * 0.075f) - swW;
                labL = swL + swW / 2 - labW / 2;
            } else {
                swW = (int) Math.min(w * 0.30f, dp(d, 200));
                swH = swW / 2;
                labW = (int) (w * 0.46f);
                labT = (int) (barTop - dp(d, 34) - labH);
                swT = labT - dp(d, 12) - swH;
                swL = (int) (w * 0.64f);
                if (swL + swW > w - dp(d, 28)) {
                    swL = w - dp(d, 28) - swW;
                }
                labL = swL + swW / 2 - labW / 2;
                if (labL < 0) {
                    labL = 0;
                }
                if (labL + labW > w) {
                    labL = w - labW;
                }
            }
            setLp(fab, swW, swH, swL, swT, Gravity.LEFT | Gravity.TOP);
            setLp(et, labW, labH, labL, labT, Gravity.LEFT | Gravity.TOP);
        } catch (Throwable t) {
            // ignore
        }
    }

    private static void hideVerticalRule(View tab, float d) {
        try {
            if (!(tab instanceof ViewGroup)) {
                return;
            }
            ViewGroup g = (ViewGroup) tab;
            for (int i = 0; i < g.getChildCount(); i++) {
                View c = g.getChildAt(i);
                if (c instanceof TextView) {
                    ViewGroup.LayoutParams lp = c.getLayoutParams();
                    if (lp != null && lp.width > 0 && lp.width <= dp(d, 4)
                            && lp.height > dp(d, 20)) {
                        c.setVisibility(View.GONE);
                    }
                }
            }
        } catch (Throwable t) {
            // ignore
        }
    }

    private static void tuneBottomBar(Activity act, View tab, int w, int h, float d, boolean landscape) {
        try {
            View fab = fieldView(act, "fab");
            View lineNode = fieldView(act, "lineNode");
            ImageView hero = sHero != null ? sHero.get() : null;

            // small chevron image (the only small ImageView in tab_main_bg)
            ImageView arrow = null;
            if (tab instanceof ViewGroup) {
                ViewGroup g = (ViewGroup) tab;
                for (int i = 0; i < g.getChildCount(); i++) {
                    View c = g.getChildAt(i);
                    if (c instanceof ImageView && c != fab && c != hero) {
                        ViewGroup.LayoutParams lp = c.getLayoutParams();
                        if (lp != null && lp.width > 0 && lp.width < w * 0.2f) {
                            arrow = (ImageView) c;
                            break;
                        }
                    }
                }
            }
            int barH = h - Math.round(0.85f * h);

            if (!landscape) {
                // portrait tablet: keep the phone arrangement, just scale the chevron
                if (arrow != null) {
                    int aw = dp(d, 22);
                    int ah = dp(d, 10);
                    setLpBottom(arrow, aw, ah, w / 2 - aw / 2, barH - dp(d, 28), Gravity.LEFT | Gravity.BOTTOM);
                }
                return;
            }

            // landscape: wide bottom panel, centred node name + subtitle
            if (arrow != null) {
                int aw = dp(d, 24);
                int ah = dp(d, 11);
                setLpBottom(arrow, aw, ah, w / 2 - aw / 2, barH - dp(d, 26), Gravity.LEFT | Gravity.BOTTOM);
            }
            if (lineNode != null) {
                setLpBottom(lineNode, (int) (w * 0.46f), dp(d, 42), (int) (w * 0.27f),
                        dp(d, 48), Gravity.LEFT | Gravity.BOTTOM);
            }
            TextView subtitle = null;
            if (tab instanceof ViewGroup) {
                ViewGroup g = (ViewGroup) tab;
                for (int i = 0; i < g.getChildCount(); i++) {
                    View c = g.getChildAt(i);
                    if (c instanceof TextView) {
                        CharSequence cs = ((TextView) c).getText();
                        if (cs != null && cs.toString().startsWith("\u72ec\u4eab")) {
                            subtitle = (TextView) c;
                            break;
                        }
                    }
                }
            }
            if (subtitle != null) {
                setLpBottom(subtitle, (int) (w * 0.46f), dp(d, 30), (int) (w * 0.27f),
                        dp(d, 14), Gravity.LEFT | Gravity.BOTTOM);
            }
        } catch (Throwable t) {
            // ignore
        }
    }
}
