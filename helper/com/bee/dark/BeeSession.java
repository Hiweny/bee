package com.bee.dark;

import android.app.Activity;
import android.content.Context;
import android.content.SharedPreferences;
import android.net.ConnectivityManager;
import android.net.NetworkInfo;
import android.os.Looper;
import android.util.Base64;
import android.util.Log;
import android.widget.EditText;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.lang.reflect.Field;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.security.MessageDigest;
import java.util.ArrayList;

import javax.crypto.Cipher;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/**
 * Keeps the login session alive.
 *
 * The backend invalidates a token as soon as the same account logs in anywhere
 * else (code 1001 "token无效" / 1003 "expire token"). The original client reacts
 * by calling logout() and jumping to LoginActivity. Here we keep the stored
 * credentials (obfuscated) and silently re-login with them to obtain a fresh
 * token, so the user stays logged in.
 */
public final class BeeSession {

    private static final String TAG = "BeeSession";
    private static final String PREF = "com.honeybee.mf1764136383";
    private static final String KEY_U = "bee_u";
    private static final String KEY_P = "bee_p";
    private static final String AES_KEY = "ks9KUrbWJj46AftX";
    private static final String SIGN_KEY = "954d976c3c9fd5e5c63dab4016cc12da";

    private static final String[] DEFAULT_DOMAINS = {
            "https://www.mb33of.cc:20000",
            "https://www.mn8lgf.cc:20000",
            "https://www.m60hxf.cc:20000",
            "https://www.mrifqf.cc:20000",
            "https://www.mjpsef.info:20000",
            "https://www.minysf.info:20000"
    };

    private static final Object LOCK = new Object();
    private static volatile long sLastTry = 0L;

    private BeeSession() {
    }

    /* ---------------------------------------------------------------- */
    /* credential storage (lightly obfuscated)                           */
    /* ---------------------------------------------------------------- */

    private static String enc(String s) {
        try {
            byte[] b = s.getBytes("UTF-8");
            byte[] o = new byte[b.length];
            for (int i = 0; i < b.length; i++) {
                o[i] = (byte) (b[i] ^ (0x5A + (i & 0x1F)));
            }
            return Base64.encodeToString(o, Base64.NO_WRAP);
        } catch (Throwable t) {
            return "";
        }
    }

    private static String dec(String s) {
        try {
            byte[] o = Base64.decode(s, Base64.NO_WRAP);
            byte[] b = new byte[o.length];
            for (int i = 0; i < o.length; i++) {
                b[i] = (byte) (o[i] ^ (0x5A + (i & 0x1F)));
            }
            return new String(b, "UTF-8");
        } catch (Throwable t) {
            return null;
        }
    }

    private static SharedPreferences sp(Context ctx) {
        return ctx.getApplicationContext().getSharedPreferences(PREF, 0);
    }

    private static String getCred(Context ctx, String key) {
        try {
            String v = sp(ctx).getString(key, "");
            if (v == null || v.length() == 0) {
                return null;
            }
            return dec(v);
        } catch (Throwable t) {
            return null;
        }
    }

    private static Field findField(Class<?> c, String name) {
        while (c != null) {
            try {
                return c.getDeclaredField(name);
            } catch (Throwable ignored) {
                c = c.getSuperclass();
            }
        }
        return null;
    }

    private static void saveCredsFrom(Context ctx, SharedPreferences sp) {
        try {
            if (!(ctx instanceof Activity)) {
                return;
            }
            Field fa = findField(ctx.getClass(), "accountEdit");
            Field fp = findField(ctx.getClass(), "passwdEdit");
            if (fa == null || fp == null) {
                return;
            }
            fa.setAccessible(true);
            fp.setAccessible(true);
            Object a = fa.get(ctx);
            Object b = fp.get(ctx);
            if (!(a instanceof EditText) || !(b instanceof EditText)) {
                return;
            }
            String u = ((EditText) a).getText().toString().trim();
            String p = ((EditText) b).getText().toString();
            if (u.length() == 0 || p.length() == 0) {
                return;
            }
            sp.edit().putString(KEY_U, enc(u)).putString(KEY_P, enc(p)).commit();
            Log.i(TAG, "credentials stored");
        } catch (Throwable t) {
            Log.w(TAG, "saveCredsFrom: " + t);
        }
    }

    /* ---------------------------------------------------------------- */
    /* hooks                                                             */
    /* ---------------------------------------------------------------- */

    /**
     * Replaces CommUrlApi.setLocalKV(ctx, "user_token", token) on successful login.
     */
    public static void onLoginSuccess(Context ctx, String key, String value) {
        if (ctx == null || key == null || value == null) {
            return;
        }
        try {
            SharedPreferences p = sp(ctx);
            p.edit().putString(key, value).commit();
            if ("user_token".equals(key) && value.length() > 0) {
                saveCredsFrom(ctx, p);
            }
        } catch (Throwable t) {
            Log.w(TAG, "onLoginSuccess: " + t);
        }
    }

    /** Replaces the "logout + open LoginActivity" reaction to an invalid token. */
    public static void onTokenInvalid(final Context ctx, int code) {
        if (ctx == null) {
            return;
        }
        final Context app = ctx.getApplicationContext();
        String u = getCred(app, KEY_U);
        String p = getCred(app, KEY_P);
        Log.i(TAG, "token invalid, code=" + code + ", savedCreds=" + (u != null && p != null));
        if (u == null || p == null) {
            return;
        }
        if (!isOnline(app)) {
            return;
        }
        long now = System.currentTimeMillis();
        synchronized (LOCK) {
            if (now - sLastTry < 12000L) {
                return;
            }
            sLastTry = now;
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            Thread t = new Thread(new Runnable() {
                public void run() {
                    relogin(app);
                }
            }, "bee-relogin");
            t.start();
        } else {
            relogin(app);
        }
    }

    private static boolean isOnline(Context ctx) {
        try {
            ConnectivityManager cm = (ConnectivityManager) ctx.getSystemService(Context.CONNECTIVITY_SERVICE);
            if (cm == null) {
                return true;
            }
            NetworkInfo ni = cm.getActiveNetworkInfo();
            return ni != null && ni.isConnected();
        } catch (Throwable t) {
            return true;
        }
    }

    /** Called when the user explicitly logs out. */
    public static void clearCreds(Context ctx) {
        if (ctx == null) {
            return;
        }
        try {
            sp(ctx).edit().remove(KEY_U).remove(KEY_P).commit();
        } catch (Throwable t) {
            // ignore
        }
    }

    /* ---------------------------------------------------------------- */
    /* silent re-login                                                   */
    /* ---------------------------------------------------------------- */

    private static void relogin(Context app) {
        synchronized (LOCK) {
            String u = getCred(app, KEY_U);
            String p = getCred(app, KEY_P);
            if (u == null || p == null) {
                return;
            }
            String sign = md5(u + p + "" + SIGN_KEY);
            ArrayList<String> domains = new ArrayList<String>();
            try {
                SharedPreferences p2 = sp(app);
                String last = p2.getString("last_active_domain", "");
                if (last != null && last.length() > 0) {
                    domains.add(last);
                }
                String links = p2.getString("api_elinks", "");
                if (links != null && links.length() > 0) {
                    JSONArray arr = new JSONArray(links);
                    for (int i = 0; i < arr.length(); i++) {
                        String d = arr.optString(i, "");
                        if (d.length() > 0 && !domains.contains(d)) {
                            domains.add(d);
                        }
                    }
                }
            } catch (Throwable t) {
                // ignore
            }
            for (int i = 0; i < DEFAULT_DOMAINS.length; i++) {
                if (!domains.contains(DEFAULT_DOMAINS[i])) {
                    domains.add(DEFAULT_DOMAINS[i]);
                }
            }

            int tried = 0;
            for (int i = 0; i < domains.size() && tried < 4; i++) {
                String d = domains.get(i);
                tried++;
                try {
                    String url = d + "/myapi/eapilogin?&phone=" + URLEncoder.encode(u, "UTF-8")
                            + "&passwd=" + URLEncoder.encode(p, "UTF-8")
                            + "&ver_code=&sign=" + sign;
                    String body = httpGet(url, 2000, 3000);
                    if (body == null || body.length() == 0) {
                        continue;
                    }
                    String json = decrypt(body);
                    if (json == null || json.length() == 0) {
                        continue;
                    }
                    JSONObject o = new JSONObject(json);
                    if (o.optInt("code", -1) != 0) {
                        Log.w(TAG, "relogin code=" + o.optInt("code", -1) + " msg=" + o.optString("msg", ""));
                        continue;
                    }
                    String token = o.optString("token", "");
                    if (token.length() == 0) {
                        continue;
                    }
                    SharedPreferences.Editor ed = sp(app).edit();
                    ed.putString("user_token", token);
                    if (o.has("level")) {
                        ed.putString("user_level", o.optString("level", "0"));
                    }
                    if (o.has("username")) {
                        ed.putString("user_nick", o.optString("username", u));
                    }
                    if (o.has("level_name")) {
                        ed.putString("level_name", o.optString("level_name", ""));
                    }
                    if (o.has("endtime")) {
                        ed.putString("user_endtime", o.optString("endtime", "0"));
                    }
                    if (o.has("expire_time")) {
                        ed.putString("expiretime", o.optString("expire_time", "0"));
                    }
                    ed.putString("last_active_domain", d);
                    ed.commit();
                    Log.i(TAG, "silent relogin ok via " + d);
                    return;
                } catch (Throwable t) {
                    Log.w(TAG, "relogin fail " + d + ": " + t);
                }
            }
            Log.w(TAG, "silent relogin failed on all domains");
        }
    }

    private static String md5(String text) {
        try {
            MessageDigest md = MessageDigest.getInstance("MD5");
            byte[] d = md.digest(text.getBytes("UTF-8"));
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < d.length; i++) {
                int v = d[i] & 0xFF;
                if (v < 16) {
                    sb.append('0');
                }
                sb.append(Integer.toHexString(v));
            }
            return sb.toString();
        } catch (Throwable t) {
            return "";
        }
    }

    private static String httpGet(String urlStr, int connectTimeout, int readTimeout) {
        HttpURLConnection conn = null;
        InputStream in = null;
        try {
            URL url = new URL(urlStr);
            conn = (HttpURLConnection) url.openConnection();
            conn.setConnectTimeout(connectTimeout);
            conn.setReadTimeout(readTimeout);
            conn.setRequestMethod("GET");
            conn.setUseCaches(false);
            int code = conn.getResponseCode();
            if (code != 200) {
                return null;
            }
            in = conn.getInputStream();
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] buf = new byte[1024];
            int n;
            while ((n = in.read(buf)) > 0) {
                bos.write(buf, 0, n);
            }
            return new String(bos.toByteArray(), "UTF-8");
        } catch (Throwable t) {
            return null;
        } finally {
            try {
                if (in != null) {
                    in.close();
                }
            } catch (Throwable ignored) {
            }
            try {
                if (conn != null) {
                    conn.disconnect();
                }
            } catch (Throwable ignored) {
            }
        }
    }

    private static String decrypt(String b64) {
        try {
            Cipher c = Cipher.getInstance("AES/CBC/NoPadding");
            byte[] k = AES_KEY.getBytes("UTF-8");
            c.init(Cipher.DECRYPT_MODE, new SecretKeySpec(k, "AES"), new IvParameterSpec(k));
            byte[] out = c.doFinal(Base64.decode(b64.trim(), 0));
            return new String(out, "UTF-8").trim();
        } catch (Throwable t) {
            return null;
        }
    }
}
