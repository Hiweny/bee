#!/usr/bin/env python3
"""Patch decoded resources / manifest / apktool.yml of the original APK."""
import os
import re
import sys

ROOT = sys.argv[1] if len(sys.argv) > 1 else "."


def patch_manifest():
    p = os.path.join(ROOT, "AndroidManifest.xml")
    s = open(p, "r", encoding="utf-8").read()
    n = s.count("@style/Theme.AppCompat.Light.NoActionBar")
    s = s.replace("@style/Theme.AppCompat.Light.NoActionBar", "@style/AppTheme.NoActionBar")
    open(p, "w", encoding="utf-8").write(s)
    print("manifest themes patched:", n)


def patch_strings():
    changed = 0
    for base in sorted(os.listdir(os.path.join(ROOT, "res"))):
        if not base.startswith("values"):
            continue
        p = os.path.join(ROOT, "res", base, "strings.xml")
        if not os.path.isfile(p):
            continue
        s = open(p, "r", encoding="utf-8").read()
        o = s
        s = re.sub(r'(<string name="app_name">)[^<]*(</string>)', r"\1bee\2", s)
        s = re.sub(r'(<string name="app_tile_name">)[^<]*(</string>)', r"\1bee\2", s)
        if s != o:
            open(p, "w", encoding="utf-8").write(s)
            changed += 1
    print("strings patched in files:", changed)


def patch_styles():
    """Light window background matches the page colour (#FEFEFE) so the letterboxed
    side bands on tablets blend with the UI column."""
    p = os.path.join(ROOT, "res", "values", "styles.xml")
    s = open(p, "r", encoding="utf-8").read()
    if 'android:windowBackground' in s.split('<style name="AppTheme.NoActionBar"', 1)[1].split('</style>', 1)[0]:
        return
    old = '<style name="AppTheme.NoActionBar" parent="@style/AppTheme">\n        <item name="android:statusBarColor">@android:color/transparent</item>'
    new = '<style name="AppTheme.NoActionBar" parent="@style/AppTheme">\n        <item name="android:windowBackground">#fffefefe</item>\n        <item name="android:statusBarColor">@android:color/transparent</item>'
    if old not in s:
        raise SystemExit("AppTheme.NoActionBar style block not found")
    s = s.replace(old, new, 1)
    open(p, "w", encoding="utf-8").write(s)
    print("styles windowBackground patched")


def patch_yml():
    p = os.path.join(ROOT, "apktool.yml")
    s = open(p, "r", encoding="utf-8").read()
    s = re.sub(r"(versionCode:\s*).*", r"\g<1>1766136389", s, count=1)
    s = re.sub(r"(versionName:\s*).*", r"\g<1>4.17641.36383-bee.7", s, count=1)
    open(p, "w", encoding="utf-8").write(s)


def main():
    patch_manifest()
    patch_strings()
    patch_styles()
    patch_yml()


if __name__ == "__main__":
    main()
