#!/usr/bin/env python3
"""Patch the decoded smali of the original APK:

1. route every programmatic colour assignment through com.bee.dark.BeeTheme
   (dark-mode adaptation that leaves light mode untouched)
2. keep the system night mode inside BaseActivity.getResources()
3. replace the "token expired -> logout + login screen" reaction with a silent
   re-login (com.bee.dark.BeeSession)
4. store the account credentials on successful login and clear them on logout
5. darken WebView pages in night mode
"""
import os
import re
import sys

ROOT = sys.argv[1] if len(sys.argv) > 1 else "."
ROOTS = [ROOT]

PACKAGE_PREFIXES = ("com/honeybee/", "com/ljoy/", "one/")

TEXT_OWNERS = {
    "TextView", "EditText", "Button", "CheckedTextView", "RadioButton",
    "CheckBox", "Switch", "ToggleButton", "AutoCompleteTextView",
    "MultiAutoCompleteTextView", "AppCompatTextView", "AppCompatRadioButton",
    "AppCompatCheckBox", "AppCompatButton", "AppCompatEditText",
}
BG_OWNERS = {
    "View", "FrameLayout", "LinearLayout", "RelativeLayout", "TextView",
    "EditText", "ListView", "GridView", "ImageView", "Button", "WebView",
    "ScrollView", "HorizontalScrollView", "TabLayout", "RoundedImageView",
    "ConstraintLayout", "CardView", "RecyclerView", "CheckBox", "Switch",
    "RadioButton", "CheckedTextView", "ToggleButton", "AbsListView",
    "ViewGroup", "ImageButton", "NestedScrollView", "Space",
}


def iter_smali():
    for base in sorted(os.listdir(ROOT)):
        if not (base == "smali" or base.startswith("smali_classes")):
            continue
        smali_root = os.path.join(ROOT, base)
        if not os.path.isdir(smali_root):
            continue
        for dirpath, _dirnames, filenames in os.walk(smali_root):
            for fn in filenames:
                if not fn.endswith(".smali"):
                    continue
                path = os.path.join(dirpath, fn)
                rel = os.path.relpath(path, smali_root)
                if not rel.startswith(PACKAGE_PREFIXES):
                    continue
                yield path


stats = {}


def bump(key, n=1):
    stats[key] = stats.get(key, 0) + n


INVOKE_RE = re.compile(
    r"^(\s*)invoke-virtual \{([vp]\d+), ([vp]\d+)\}, L([\w/$]+);->(setTextColor|setHintTextColor|setBackgroundColor)\(I\)V\s*$"
)
SHAPE_RE = re.compile(
    r"^(\s*)invoke-virtual \{([vp]\d+), ([vp]\d+)\}, Landroid/graphics/drawable/GradientDrawable;->setColor\(I\)V\s*$"
)
SIZE_RE = re.compile(
    r"^(\s*)invoke-virtual \{([vp]\d+), ([vp]\d+)\}, L([\w/$]+);->setTextSize\(F\)V\s*$"
)
STROKE_RE = re.compile(
    r"^(\s*)invoke-virtual \{([vp]\d+), ([vp]\d+), ([vp]\d+)\}, Landroid/graphics/drawable/GradientDrawable;->setStroke\(II\)V\s*$"
)


def simple_name(owner):
    return owner.rsplit("/", 1)[-1]


def patch_colors(path):
    with open(path, "r", encoding="utf-8") as f:
        lines = f.readlines()
    changed = False
    out = []
    for line in lines:
        m = INVOKE_RE.match(line)
        if m:
            indent, r1, r2, owner, method = m.groups()
            sn = simple_name(owner)
            if method == "setTextColor" and sn in TEXT_OWNERS:
                out.append(
                    "%sinvoke-static {%s, %s}, Lcom/bee/dark/BeeTheme;->setTextColor(Landroid/widget/TextView;I)V\n"
                    % (indent, r1, r2)
                )
                bump("setTextColor")
                changed = True
                continue
            if method == "setHintTextColor" and sn in TEXT_OWNERS:
                out.append(
                    "%sinvoke-static {%s, %s}, Lcom/bee/dark/BeeTheme;->setHintTextColor(Landroid/widget/TextView;I)V\n"
                    % (indent, r1, r2)
                )
                bump("setHintTextColor")
                changed = True
                continue
            if method == "setBackgroundColor" and sn in BG_OWNERS:
                out.append(
                    "%sinvoke-static {%s, %s}, Lcom/bee/dark/BeeTheme;->setBackgroundColor(Landroid/view/View;I)V\n"
                    % (indent, r1, r2)
                )
                bump("setBackgroundColor")
                changed = True
                continue
        m = SHAPE_RE.match(line)
        if m:
            indent, r1, r2 = m.groups()
            out.append(
                "%sinvoke-static {%s, %s}, Lcom/bee/dark/BeeTheme;->setShapeColor(Landroid/graphics/drawable/GradientDrawable;I)V\n"
                % (indent, r1, r2)
            )
            bump("GradientDrawable.setColor")
            changed = True
            continue
        m = STROKE_RE.match(line)
        if m:
            indent, r1, r2, r3 = m.groups()
            out.append(
                "%sinvoke-static {%s, %s, %s}, Lcom/bee/dark/BeeTheme;->setStroke(Landroid/graphics/drawable/GradientDrawable;II)V\n"
                % (indent, r1, r2, r3)
            )
            bump("GradientDrawable.setStroke")
            changed = True
            continue
        m = SIZE_RE.match(line)
        if m:
            indent, r1, r2, owner = m.groups()
            sn = simple_name(owner)
            if sn in TEXT_OWNERS:
                out.append(
                    "%sinvoke-static {%s, %s}, Lcom/bee/dark/BeeTheme;->setTextSize(Landroid/widget/TextView;F)V\n"
                    % (indent, r1, r2)
                )
                bump("setTextSize")
                changed = True
                continue
        out.append(line)
    if changed:
        with open(path, "w", encoding="utf-8") as f:
            f.writelines(out)


def find_first_instr_index(lines, start):
    """index of the first real instruction after the method header."""
    i = start
    in_annotation = False
    while i < len(lines):
        s = lines[i].strip()
        if s.startswith(".annotation"):
            in_annotation = True
        elif s.startswith(".end annotation"):
            in_annotation = False
        elif not in_annotation and s and not s.startswith(".") and not s.startswith("#"):
            return i
        i += 1
    return len(lines)


def inject_method_entry(path, method_sig, inject_lines):
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    marker = ".method " + method_sig
    idx = content.find(marker)
    if idx < 0:
        return False
    end = content.find(".end method", idx)
    block = content[idx:end]
    lines = block.splitlines(True)
    ins = find_first_instr_index(lines, 1)
    new_block = "".join(lines[:ins]) + "".join(inject_lines) + "".join(lines[ins:])
    content = content[:idx] + new_block + content[end:]
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)
    return True


def patch_base_activity():
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/BaseActivity.smali")
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    m = re.search(
        r"\.method public getResources\(\)Landroid/content/res/Resources;.*?\.end method",
        content,
        re.S,
    )
    if not m:
        raise SystemExit("BaseActivity.getResources not found")
    new_method = """.method public getResources()Landroid/content/res/Resources;
    .locals 2
    .annotation build Lorg/jetbrains/annotations/NotNull;
    .end annotation

    invoke-super {p0}, Landroid/support/v7/app/AppCompatActivity;->getResources()Landroid/content/res/Resources;

    move-result-object v0

    # keep the system night mode + fixed-px defaults (original used setToDefaults),
    # and on wide tablet windows size the content to a centred phone-proportion canvas
    invoke-static {v0, p0}, Lcom/bee/dark/BeeTheme;->fixConfig(Landroid/content/res/Resources;Landroid/content/Context;)V

    return-object v0
.end method"""
    content = content[: m.start()] + new_method + content[m.end():]
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)
    bump("BaseActivity.getResources")


def patch_comm_url_api():
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/CommUrlApi.smali")
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()

    old = """    sget-object p2, Lcom/honeybee/mf1764136383/ui/CommUrlApi;->INSTANCE:Lcom/honeybee/mf1764136383/ui/CommUrlApi;

    invoke-virtual {p2, p1}, Lcom/honeybee/mf1764136383/ui/CommUrlApi;->logout(Landroid/content/Context;)V

    .line 1145
    new-instance p2, Landroid/content/Intent;

    const-class v0, Lcom/honeybee/mf1764136383/ui/LoginActivity;

    invoke-direct {p2, p1, v0}, Landroid/content/Intent;-><init>(Landroid/content/Context;Ljava/lang/Class;)V

    .line 1146
    invoke-virtual {p1, p2}, Landroid/content/Context;->startActivity(Landroid/content/Intent;)V

    const/4 p1, 0x0

    return p1"""
    new = """    # token rejected by the server: keep the local session and silently re-login
    invoke-static {p1, p2}, Lcom/bee/dark/BeeSession;->onTokenInvalid(Landroid/content/Context;I)V

    return v1"""
    if content.count(old) != 1:
        raise SystemExit("updateUserInfo invalid-code block not found (%d)" % content.count(old))
    content = content.replace(old, new)
    bump("updateUserInfo")

    with open(path, "w", encoding="utf-8") as f:
        f.write(content)

    ok = inject_method_entry(
        path,
        "public final logout(Landroid/content/Context;)V",
        ["    invoke-static {p1}, Lcom/bee/dark/BeeSession;->clearCreds(Landroid/content/Context;)V\n\n"],
    )
    if not ok:
        raise SystemExit("logout not found")
    bump("logout")


def patch_login_tasks():
    for cls in ("LoginTask", "RegisterTask"):
        path = os.path.join(
            ROOT,
            "smali/com/honeybee/mf1764136383/ui/LoginActivity$%s.smali" % cls,
        )
        with open(path, "r", encoding="utf-8") as f:
            lines = f.readlines()
        key_idx = None
        for i, line in enumerate(lines):
            if 'const-string v2, "user_token"' in line:
                key_idx = i
                break
        if key_idx is None:
            raise SystemExit("user_token key not found in %s" % path)
        done = False
        for i in range(key_idx, min(key_idx + 60, len(lines))):
            if "->setLocalKV(Landroid/content/Context;Ljava/lang/String;Ljava/lang/String;)V" in lines[i]:
                lines[i] = "    invoke-static {v1, v2, p1}, Lcom/bee/dark/BeeSession;->onLoginSuccess(Landroid/content/Context;Ljava/lang/String;Ljava/lang/String;)V\n"
                done = True
                break
        if not done:
            raise SystemExit("setLocalKV(user_token) not found in %s" % path)
        with open(path, "w", encoding="utf-8") as f:
            f.writelines(lines)
        bump("login token save")


def patch_webviews():
    for base in sorted(os.listdir(ROOT)):
        if not (base == "smali" or base.startswith("smali_classes")):
            continue
        smali_root = os.path.join(ROOT, base)
        for dirpath, _d, filenames in os.walk(smali_root):
            for fn in filenames:
                if not fn.endswith(".smali"):
                    continue
                path = os.path.join(dirpath, fn)
                rel = os.path.relpath(path, smali_root)
                if not rel.startswith(PACKAGE_PREFIXES):
                    continue
                with open(path, "r", encoding="utf-8") as f:
                    content = f.read()
                sig = "public onPageFinished(Landroid/webkit/WebView;Ljava/lang/String;)V"
                if sig not in content:
                    continue
                if "BeeTheme;->darkenWebView" in content:
                    continue
                if inject_method_entry(
                    path,
                    sig,
                    ["    invoke-static {p1}, Lcom/bee/dark/BeeTheme;->darkenWebView(Landroid/webkit/WebView;)V\n\n"],
                ):
                    bump("webview darken")


def patch_hero_background():
    """MainActivity.layout_init(): swap the bee-logo ImageView for the full-body
    character artwork (drawable/bee_bg, night variant picked automatically)."""
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/MainActivity.smali")
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    old = "    invoke-virtual {v10, v3, v5}, Landroid/widget/FrameLayout;->addView(Landroid/view/View;Landroid/view/ViewGroup$LayoutParams;)V"
    new = "    invoke-static {v3, v5, v10}, Lcom/bee/dark/BeeArt;->placeHero(Landroid/view/View;Landroid/view/ViewGroup$LayoutParams;Landroid/widget/FrameLayout;)V"
    if content.count(old) != 1:
        raise SystemExit("hero addView call not found (%d)" % content.count(old))
    content = content.replace(old, new)
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)
    bump("hero background")


def patch_promo_texts():
    """Remove the modder's promo copy (tg group / 123123 hint) and stop forcing t.me links."""
    # 1) login page 123123 hint: clear text AND hide the row (it was clickable and
    #    opened the "forgot password" ad page)
    login = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/LoginActivity.smali")
    with open(login, "r", encoding="utf-8") as f:
        lines = f.readlines()
    lit = r'"\u8d26\u53f7\u5bc6\u7801\u90fd\u662f123123\uff0c\u4e0d\u8981\u586b123456"'
    for i, line in enumerate(lines):
        if line.strip().startswith("const-string v2, ") and lit in line:
            lines[i] = '    const-string v2, ""\n'
            for j in range(i + 1, min(i + 10, len(lines))):
                m = re.match(r'^\s*invoke-virtual \{(v\d+), v2\}, Landroid/widget/TextView;->setText\(Ljava/lang/CharSequence;\)V', lines[j])
                if m:
                    tv = m.group(1)
                    ins = ("\n    const/16 v2, 0x8\n\n"
                           "    invoke-virtual {%s, v2}, Landroid/widget/TextView;->setVisibility(I)V\n" % tv)
                    lines.insert(j + 1, ins)
                    bump("123123 hint removed", 1)
                    break
            else:
                raise SystemExit("setText for 123123 hint not found")
            break
    else:
        raise SystemExit("123123 hint literal not found")
    with open(login, "w", encoding="utf-8") as f:
        f.writelines(lines)

    # 2) remaining promo strings: tg banner text -> "" ; forced t.me urls -> project repo
    reps = [
        (r'const-string (v\d+|p\d+), "\\u66f4\\u591a\\u7834\\u89e3\\u8d44\\u6e90tg\\u7fa4\\uff1at\.me/oiomua"',
         r'const-string \1, ""', "promo text"),
        (r'const-string (v\d+|p\d+), "https://t\.me/oiomua"',
         r'const-string \1, "https://github.com/Hiweny/bee"', "tg url"),
    ]
    for base in sorted(os.listdir(ROOT)):
        if not (base == "smali" or base.startswith("smali_classes")):
            continue
        smali_root = os.path.join(ROOT, base)
        for dirpath, _d, filenames in os.walk(smali_root):
            for fn in filenames:
                if not fn.endswith(".smali"):
                    continue
                path = os.path.join(dirpath, fn)
                rel = os.path.relpath(path, smali_root)
                if not rel.startswith(PACKAGE_PREFIXES):
                    continue
                with open(path, "r", encoding="utf-8") as f:
                    src = f.read()
                out = src
                for pat, rep, key in reps:
                    out, n = re.subn(pat, rep, out)
                    if n:
                        bump(key, n)
                if out != src:
                    with open(path, "w", encoding="utf-8") as f:
                        f.write(out)


def patch_tab_icons_down():
    """Dark mode paints an opaque status bar over the edge-to-edge content, which
    clipped the top of the four top-bar buttons. Move them down a little
    (top margin coefficient 0.05 -> 0.062 of the height)."""
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/MainActivity.smali")
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    start = content.find(".method public final tab_init()V")
    end = content.find(".end method", start)
    if start < 0 or end < 0:
        raise SystemExit("tab_init not found")
    block = content[start:end]
    old = "const-wide v14, 0x3fa999999999999aL    # 0.05"
    new = "const-wide v14, 0x3fafbe76c8b43958L    # 0.062"
    if old not in block:
        raise SystemExit("tab_init top margin constant not found")
    block = block.replace(old, new, 1)
    content = content[:start] + block + content[end:]
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)
    bump("tab icons down")


def patch_hero_animation():
    """Replay the hero entrance animation each time the home activity resumes."""
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/MainActivity.smali")
    ok = inject_method_entry(
        path,
        "public onResume()V",
        ["    invoke-static/range {p0 .. p0}, Lcom/bee/dark/BeeArt;->tuneHome(Landroid/app/Activity;)V\n\n",
         "    invoke-static {}, Lcom/bee/dark/BeeArt;->animateHero()V\n\n"],
    )
    if not ok:
        raise SystemExit("MainActivity.onResume not found")
    bump("hero animation hook")


def patch_home_layout():
    """Call BeeArt.tuneHome(this) at the end of MainActivity.layout_init(): hides
    the connection banners, shrinks the toggle into the bottom-right of the art
    and moves the expiry label under it."""
    path = os.path.join(ROOT, "smali/com/honeybee/mf1764136383/ui/MainActivity.smali")
    with open(path, "r", encoding="utf-8") as f:
        content = f.read()
    start = content.find(".method public final layout_init()V")
    if start < 0:
        raise SystemExit("layout_init not found")
    end = content.find(".end method", start)
    block = content[start:end]
    idx = block.rfind("    return-void")
    if idx < 0:
        raise SystemExit("layout_init return not found")
    block = (block[:idx]
             + "    invoke-static/range {p0 .. p0}, Lcom/bee/dark/BeeArt;->tuneHome(Landroid/app/Activity;)V\n\n"
             + block[idx:])
    content = content[:start] + block + content[end:]
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)
    bump("home controls tuned")


def main():
    for path in iter_smali():
        patch_colors(path)
    patch_base_activity()
    patch_comm_url_api()
    patch_login_tasks()
    patch_webviews()
    patch_hero_background()
    patch_promo_texts()
    patch_tab_icons_down()
    patch_hero_animation()
    patch_home_layout()
    print("smali patch stats:", stats)


if __name__ == "__main__":
    main()
