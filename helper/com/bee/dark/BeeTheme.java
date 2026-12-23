package com.bee.dark;

import android.app.Activity;
import android.content.Context;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.content.res.Resources;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.Rect;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Looper;
import android.util.DisplayMetrics;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewParent;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.WindowMetrics;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.widget.FrameLayout;
import android.widget.TextView;

import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.WeakHashMap;

/**
 * Runtime dark theme engine for the repackaged "bee" client.
 *
 * Light mode returns every colour untouched (the original look is preserved).
 * Night mode is decided by the system configuration (Resources.getSystem()),
 * which is refreshed on every Activity (re)creation in BaseActivity.getResources().
 */
public final class BeeTheme {

    // 0 = unknown, 1 = night, 2 = day
    private static volatile int sNight = 0;

    private static final WeakHashMap<View, Integer> sOrigText = new WeakHashMap<View, Integer>();

    private BeeTheme() {
    }

    /* ---------------------------------------------------------------- */
    /* night detection                                                   */
    /* ---------------------------------------------------------------- */

    public static boolean isNight() {
        int n = sNight;
        if (n != 0) {
            return n == 1;
        }
        return sysNight();
    }

    private static boolean sysNight() {
        try {
            Configuration c = Resources.getSystem().getConfiguration();
            return (c.uiMode & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES;
        } catch (Throwable t) {
            return false;
        }
    }

    /**
     * Replacement body for BaseActivity.getResources(): the original app reset the
     * whole resource configuration to defaults (which also forced day mode).
     * We keep that behaviour (fixed px design) but preserve the system night bit.
     *
     * Wide windows (tablets / foldables / split screen) get a phone-proportioned
     * canvas: the virtual display metrics are narrowed to the canvas width and the
     * activity content view is actually resized and centred so that "match_parent"
     * roots agree with the virtual width. The window background fills the side
     * bands, and the same logic works in both orientations.
     */
    public static void fixConfig(Resources res, Context ctx) {
        try {
            Configuration cur = res.getConfiguration();
            int mode = cur.uiMode & Configuration.UI_MODE_NIGHT_MASK;
            boolean night = (mode == Configuration.UI_MODE_NIGHT_YES);
            sNight = night ? 1 : 2;

            Configuration def = new Configuration();
            def.setToDefaults();
            def.uiMode = (def.uiMode & ~Configuration.UI_MODE_NIGHT_MASK) | mode;

            DisplayMetrics dm = null;
            int canvasW = 0;
            try {
                float density = res.getDisplayMetrics().density;
                int[] real = null;
                if (ctx != null) {
                    synchronized (sWinSize) {
                        real = sWinSize.get(ctx);
                    }
                    if (real == null) {
                        real = windowContentSize(ctx);
                        if (real != null) {
                            synchronized (sWinSize) {
                                sWinSize.put(ctx, real);
                            }
                        }
                    }
                }
                if (ctx != null && real != null && density > 0f && ctx instanceof Activity) {
                    float wDp = real[0] / density;
                    float hDp = real[1] / density;
                    // only wide, tablet-like windows (a phone in landscape is too short)
                    if (wDp >= 600f && hDp >= 480f) {
                        // phone-like canvas: width follows height at ~0.52 aspect
                        int colWdp = Math.round(hDp * 0.52f);
                        int maxWdp = Math.round(wDp);
                        if (colWdp > maxWdp) {
                            colWdp = maxWdp;
                        }
                        if (colWdp < 320) {
                            colWdp = 320;
                        }
                        int colWpx = Math.min(real[0], (int) (colWdp * density));
                        if (colWpx < real[0]) {
                            DisplayMetrics m = new DisplayMetrics();
                            m.setTo(res.getDisplayMetrics());
                            m.widthPixels = colWpx;
                            m.heightPixels = real[1];
                            dm = m;
                            canvasW = colWpx;
                            def.screenWidthDp = colWdp;
                            def.screenHeightDp = Math.max(1, Math.round(hDp));
                            def.smallestScreenWidthDp = Math.min(320, colWdp);
                            def.orientation = Configuration.ORIENTATION_PORTRAIT;
                        }
                    }
                }
            } catch (Throwable t) {
                dm = null;
                canvasW = 0;
            }
            if (dm == null) {
                dm = res.getDisplayMetrics();
            }
            res.updateConfiguration(def, dm);
            if (canvasW > 0 && ctx instanceof Activity) {
                applyCanvas((Activity) ctx, canvasW);
            }
        } catch (Throwable t) {
            try {
                sNight = sysNight() ? 1 : 2;
            } catch (Throwable ignored) {
            }
        }
    }

    private static final WeakHashMap<Context, int[]> sWinSize = new WeakHashMap<Context, int[]>();

    private static int[] windowContentSize(Context ctx) {
        try {
            WindowManager wm = (WindowManager) ctx.getSystemService(Context.WINDOW_SERVICE);
            if (wm == null) {
                return null;
            }
            if (Build.VERSION.SDK_INT >= 30) {
                WindowMetrics wmet = wm.getCurrentWindowMetrics();
                if (wmet != null) {
                    Rect b = wmet.getBounds();
                    WindowInsets wi = wmet.getWindowInsets();
                    Insets ins = wi.getInsetsIgnoringVisibility(WindowInsets.Type.systemBars());
                    int w = b.width() - ins.left - ins.right;
                    int h = b.height() - ins.top - ins.bottom;
                    if (w > 0 && h > 0) {
                        return new int[]{w, h};
                    }
                }
            }
            DisplayMetrics rm = new DisplayMetrics();
            wm.getDefaultDisplay().getRealMetrics(rm);
            if (rm.widthPixels > 0 && rm.heightPixels > 0) {
                return new int[]{rm.widthPixels, rm.heightPixels};
            }
        } catch (Throwable t) {
            // fall through
        }
        try {
            DisplayMetrics sm = Resources.getSystem().getDisplayMetrics();
            return new int[]{sm.widthPixels, sm.heightPixels};
        } catch (Throwable t) {
            return null;
        }
    }

    private static final WeakHashMap<View, int[]> sAppliedCanvas = new WeakHashMap<View, int[]>();

    /**
     * Constrain the activity content to the virtual canvas width and centre it.
     * Uses horizontal padding on android.R.id.content (whose parent can be a
     * FrameLayout or a LinearLayout depending on the theme) so every
     * match_parent root inside the activity measures to the canvas width, while
     * the window background fills the side bands.
     */
    private static void applyCanvas(final Activity act, final int canvasWpx) {
        try {
            if (Looper.myLooper() != Looper.getMainLooper()) {
                act.runOnUiThread(new Runnable() {
                    public void run() {
                        applyCanvas(act, canvasWpx);
                    }
                });
                return;
            }
            if (act.getWindow() == null) {
                return;
            }
            View decor = act.getWindow().getDecorView();
            if (decor == null) {
                return;
            }
            final View content = decor.findViewById(android.R.id.content);
            if (content == null) {
                return;
            }
            int fullW = content.getWidth();
            if (fullW <= 0) {
                // not laid out yet: retry once the content view has a size
                if (!sPendingCanvas.containsKey(content)) {
                    sPendingCanvas.put(content, Boolean.TRUE);
                    content.post(new Runnable() {
                        public void run() {
                            synchronized (sPendingCanvas) {
                                sPendingCanvas.remove(content);
                            }
                            applyCanvas(act, canvasWpx);
                        }
                    });
                }
                return;
            }
            int pad = (fullW - canvasWpx) / 2;
            if (pad < 0) {
                pad = 0;
            }
            int curL = content.getPaddingLeft();
            int curR = content.getPaddingRight();
            boolean changed = false;
            synchronized (sAppliedCanvas) {
                int[] prev = sAppliedCanvas.get(content);
                if (prev == null || prev[0] != canvasWpx || prev[1] != fullW) {
                    content.setTranslationX(0f);
                    if (curL != pad || curR != pad) {
                        content.setPadding(pad, content.getPaddingTop(), pad, content.getPaddingBottom());
                    }
                    sAppliedCanvas.put(content, new int[]{canvasWpx, fullW, pad});
                    changed = true;
                }
            }
            if (!changed && (curL != pad || curR != pad)) {
                content.setPadding(pad, content.getPaddingTop(), pad, content.getPaddingBottom());
            }
        } catch (Throwable t) {
            // best effort
        }
    }

    private static final java.util.WeakHashMap<View, Boolean> sPendingCanvas =
            new java.util.WeakHashMap<View, Boolean>();

    /* ---------------------------------------------------------------- */
    /* palette                                                           */
    /* ---------------------------------------------------------------- */

    private static final int C_PAGE = 0x080E20;
    private static final int C_PAGE_BLACK = 0x070B18;
    private static final int C_SURFACE = 0x181C25;
    private static final int C_SURFACE_2 = 0x1A1F2A;
    private static final int C_ELEV = 0x252B38;
    private static final int C_LINE = 0x2A3140;
    private static final int C_NAVY_BG = 0x1B2360;
    private static final int C_TEXT = 0xE7EBFF;
    private static final int C_TEXT_SOFT = 0xC7D0E4;
    private static final int C_TEXT_DIM = 0x9BA5BA;
    private static final int C_DARK_ON_ACCENT = 0xFF0B0E16;

    private static int withA(int rgb, int a) {
        return (a << 24) | (rgb & 0x00FFFFFF);
    }

    private static int bump(int a) {
        if (a == 0 || a >= 0xFF) {
            return a;
        }
        return Math.max(a, 0xCC);
    }

    /* ---------------------------------------------------------------- */
    /* colour mapping                                                    */
    /* ---------------------------------------------------------------- */

    public static int mapBg(int argb) {
        if (!isNight()) {
            return argb;
        }
        int a = argb >>> 24;
        if (a == 0) {
            return argb;
        }
        int rgb = argb & 0x00FFFFFF;

        if (a < 0xF0) {
            // translucent layers (scrims, overlays)
            if (rgb == 0x020048) {
                return withA(C_NAVY_BG, Math.min(a + 0x40, 0xFF));
            }
            float[] hsv = hsv(rgb);
            if (hsv[2] >= 0.70f && hsv[1] < 0.25f) {
                // translucent white -> translucent dark
                return withA(C_PAGE_BLACK, Math.min(a, 0xCC));
            }
            return argb;
        }

        switch (rgb) {
            case 0xFFFFFF:
            case 0xFEFEFE:
            case 0xFDFDFD:
                return withA(C_PAGE, a);
            case 0xF3F2F6:
            case 0xF3F8FA:
            case 0xF5F5F5:
            case 0xFAFAFA:
                return withA(C_SURFACE_2, a);
            case 0xE5E4E9:
            case 0xE4E4E9:
            case 0xE0E0E0:
            case 0xCCCCCC:
            case 0xD0D0D0:
                return withA(C_ELEV, a);
            case 0x020048:
                return withA(C_NAVY_BG, a);
            case 0x1D222E:
                return withA(C_SURFACE_2, a);
            case 0x2D3344:
                return withA(C_LINE, a);
            case 0x203D52:
                return withA(0x213244, a);
            case 0x000000:
                return withA(C_PAGE_BLACK, a);
            case 0x899ABD:
                return withA(0x8296C6, a);
            default:
                break;
        }

        float[] hsv = hsv(rgb);
        float s = hsv[1];
        float v = hsv[2];
        if (s >= 0.35f) {
            if (hsv[0] >= 205f && hsv[0] <= 265f && v < 0.45f) {
                // any very dark navy-ish surface
                return withA(C_NAVY_BG, a);
            }
            return argb;
        }
        // neutral fallbacks
        if (v >= 0.90f) {
            return withA(C_PAGE, a);
        }
        if (v >= 0.78f) {
            return withA(C_SURFACE, a);
        }
        if (v >= 0.55f) {
            return withA(C_ELEV, a);
        }
        if (v >= 0.25f) {
            return withA(C_LINE, a);
        }
        return withA(C_SURFACE_2, a);
    }

    /** Text colour mapping (pure). */
    public static int mapTextColor(int argb) {
        if (!isNight()) {
            return argb;
        }
        int a = argb >>> 24;
        if (a == 0) {
            return argb;
        }
        int rgb = argb & 0x00FFFFFF;
        int out;
        int outA = a;
        switch (rgb) {
            case 0x020048:
                out = C_TEXT;
                outA = bump(a);
                break;
            case 0x000000:
                out = 0xE3E8F4;
                outA = bump(a);
                break;
            case 0x999999:
                out = C_TEXT_DIM;
                break;
            case 0x626875:
                out = 0x929CB2;
                break;
            case 0x2D3344:
            case 0x1D222E:
                out = C_TEXT_SOFT;
                outA = bump(a);
                break;
            case 0x203D52:
                out = 0xBFD3E8;
                outA = bump(a);
                break;
            default:
                out = fallbackText(rgb);
                break;
        }
        return withA(out, outA);
    }

    private static int fallbackText(int rgb) {
        float[] hsv = hsv(rgb);
        float h = hsv[0];
        float s = hsv[1];
        float v = hsv[2];
        if (s >= 0.35f) {
            if (h >= 200f && h <= 265f && v < 0.45f) {
                return 0xDCE4FF;
            }
            if (v < 0.40f) {
                hsv[2] = 0.68f;
                hsv[1] = Math.max(0.45f, s * 0.85f);
                return Color.HSVToColor(hsv) & 0x00FFFFFF;
            }
            return rgb;
        }
        if (v >= 0.80f) {
            return rgb;
        }
        if (v >= 0.55f) {
            return 0xA7B0C4;
        }
        if (v >= 0.25f) {
            return C_TEXT_SOFT;
        }
        return 0xE4E9F5;
    }

    private static float[] hsv(int rgb) {
        float[] hsv = new float[3];
        Color.colorToHSV(0xFF000000 | (rgb & 0x00FFFFFF), hsv);
        return hsv;
    }

    private static boolean isDark(int argb) {
        int r = (argb >> 16) & 0xFF;
        int g = (argb >> 8) & 0xFF;
        int b = argb & 0xFF;
        double lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return lum < 0.5;
    }

    private static boolean isBrightAccent(int argb) {
        if ((argb >>> 24) < 0x80) {
            return false;
        }
        float[] hsv = hsv(argb & 0x00FFFFFF);
        return hsv[2] >= 0.55f && hsv[1] >= 0.30f;
    }

    /* ---------------------------------------------------------------- */
    /* background inspection                                             */
    /* ---------------------------------------------------------------- */

    private static Integer colorOf(Drawable d) {
        if (d == null) {
            return null;
        }
        try {
            if (d instanceof ColorDrawable) {
                return Integer.valueOf(((ColorDrawable) d).getColor());
            }
            if (d instanceof GradientDrawable) {
                if (Build.VERSION.SDK_INT >= 24) {
                    Method m = GradientDrawable.class.getMethod("getColor");
                    Object r = m.invoke(d);
                    if (r instanceof ColorStateList) {
                        return Integer.valueOf(((ColorStateList) r).getDefaultColor());
                    }
                } else {
                    Field f = GradientDrawable.class.getDeclaredField("mFillPaint");
                    f.setAccessible(true);
                    Object p = f.get(d);
                    if (p instanceof android.graphics.Paint) {
                        return Integer.valueOf(((android.graphics.Paint) p).getColor());
                    }
                }
            }
        } catch (Throwable t) {
            // ignore
        }
        return null;
    }

    private static int findBg(View v) {
        View cur = v;
        for (int i = 0; i < 2 && cur != null; i++) {
            Integer c = colorOf(cur.getBackground());
            if (c != null && (c.intValue() >>> 24) >= 0x60) {
                return c.intValue();
            }
            ViewParent p = cur.getParent();
            cur = (p instanceof View) ? (View) p : null;
        }
        return 0;
    }

    /* ---------------------------------------------------------------- */
    /* view hooks (called from patched smali)                            */
    /* ---------------------------------------------------------------- */

    public static void setTextColor(TextView v, int color) {
        if (v == null) {
            return;
        }
        if (!isNight()) {
            v.setTextColor(color);
            return;
        }
        synchronized (sOrigText) {
            sOrigText.put(v, Integer.valueOf(color));
        }
        if (isBrightAccent(findBg(v))) {
            v.setTextColor(isDark(color) ? C_DARK_ON_ACCENT : color);
            return;
        }
        v.setTextColor(mapTextColor(color));
    }

    public static void setHintTextColor(TextView v, int color) {
        if (v == null) {
            return;
        }
        v.setHintTextColor(isNight() ? mapTextColor(color) : color);
    }

    public static void setBackgroundColor(View v, int color) {
        if (v == null) {
            return;
        }
        if (!isNight()) {
            v.setBackgroundColor(color);
            return;
        }
        int mapped = mapBg(color);
        v.setBackgroundColor(mapped);
        if (v instanceof TextView && isBrightAccent(mapped)) {
            Integer orig;
            synchronized (sOrigText) {
                orig = sOrigText.get(v);
            }
            if (orig != null && isDark(orig.intValue())) {
                ((TextView) v).setTextColor(C_DARK_ON_ACCENT);
            }
        }
    }

    public static void setShapeColor(GradientDrawable d, int color) {
        if (d == null) {
            return;
        }
        d.setColor(isNight() ? mapBg(color) : color);
    }

    public static void setStroke(GradientDrawable d, int width, int color) {
        if (d == null) {
            return;
        }
        int c = color;
        if (isNight()) {
            int rgb = color & 0x00FFFFFF;
            if (rgb == 0xCCCCCC || rgb == 0xFFFFFF || rgb == 0xFEFEFE) {
                c = withA(0x39424F, color >>> 24);
            } else {
                c = mapBg(color);
            }
        }
        d.setStroke(width, c);
    }

    /**
     * Dark adaptation for server-rendered HTML pages shown in WebViews.
     * Called from patched WebViewClient.onPageFinished implementations.
     */
    public static void darkenWebView(WebView web) {
        if (web == null || !isNight()) {
            return;
        }
        try {
            web.setBackgroundColor(0xFF101319);
            WebSettings s = web.getSettings();
            if (s != null) {
                s.setJavaScriptEnabled(true);
            }
            String js = "(function(){try{"
                    + "var st=document.createElement('style');"
                    + "st.id='bee-dark';"
                    + "st.innerHTML='html{background:#101319 !important;filter:invert(0.93) hue-rotate(180deg) !important;} "
                    + "img,video,picture,canvas,iframe,svg,embed,object{filter:invert(1) hue-rotate(180deg) !important;}';"
                    + "(document.head||document.documentElement).appendChild(st);"
                    + "}catch(e){}})();";
            web.evaluateJavascript(js, null);
        } catch (Throwable t) {
            // ignore
        }
    }
}
