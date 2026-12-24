using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace BeeClient;

public static class Gfx
{
    public static float S(Control c) => c.DeviceDpi / 96f;

    public static GraphicsPath RoundPath(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            p.AddRectangle(r);
            return p;
        }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Color color, RectangleF r, float radius)
    {
        using var path = RoundPath(r, radius);
        using var b = new SolidBrush(color);
        g.FillPath(b, path);
    }

    public static void FillRoundGradient(Graphics g, RectangleF r, float radius, Color c1, Color c2, float angle = 90f)
    {
        using var path = RoundPath(r, radius);
        using var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), c1, c2, angle);
        g.FillPath(b, path);
    }

    public static void DrawRound(Graphics g, Color color, RectangleF r, float radius, float width = 1f)
    {
        using var path = RoundPath(r, radius);
        using var pen = new Pen(color, width) { Alignment = PenAlignment.Center };
        g.DrawPath(pen, path);
    }

    public static void FillCircle(Graphics g, Color color, float cx, float cy, float radius)
    {
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - radius, cy - radius, radius * 2, radius * 2);
    }

    public static Color A(Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    private static string _familyName;

    private static string ResolveFamily()
    {
        if (_familyName != null) return _familyName;
        string[] wanted =
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC",
            "WenQuanYi Micro Hei", "SimHei", "Segoe UI",
        };
        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var col = new InstalledFontCollection())
            {
                foreach (var f in col.Families) names.Add(f.Name);
            }
            foreach (var w in wanted)
            {
                if (names.Contains(w)) { _familyName = w; return _familyName; }
            }
            foreach (var n in names)
            {
                if (n.Contains("YaHei") || n.Contains("CJK") || n.Contains("Hei"))
                {
                    _familyName = n;
                    return _familyName;
                }
            }
        }
        catch { }
        _familyName = "Segoe UI";
        return _familyName;
    }

    public static Font FontPx(float px, FontStyle style = FontStyle.Regular)
    {
        try { return new Font(ResolveFamily(), px, style, GraphicsUnit.Pixel); }
        catch
        {
            try { return new Font("Segoe UI", px, style, GraphicsUnit.Pixel); }
            catch { return new Font(FontFamily.GenericSansSerif, px, style, GraphicsUnit.Pixel); }
        }
    }

    public static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect,
        StringAlignment h = StringAlignment.Center, StringAlignment v = StringAlignment.Center, bool wrap = false)
    {
        using var b = new SolidBrush(color);
        using var sf = new StringFormat
        {
            Alignment = h,
            LineAlignment = v,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        if (!wrap)
        {
            sf.FormatFlags = StringFormatFlags.NoWrap;
        }
        g.DrawString(text ?? "", font, b, rect, sf);
    }

    public static RectangleF Fit(RectangleF bounds, float imgW, float imgH, bool cover)
    {
        float scale = cover
            ? Math.Max(bounds.Width / imgW, bounds.Height / imgH)
            : Math.Min(bounds.Width / imgW, bounds.Height / imgH);
        float w = imgW * scale, h = imgH * scale;
        return new RectangleF(bounds.X + (bounds.Width - w) / 2f, bounds.Y + (bounds.Height - h) / 2f, w, h);
    }

    public static void DrawImageSmooth(Graphics g, Image img, RectangleF dst)
    {
        var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(img, Rectangle.Round(dst), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attrs);
        attrs.Dispose();
    }

    public static void SetQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.CompositingQuality = CompositingQuality.HighQuality;
    }
}

public static class Assets
{
    private static Bitmap _hero, _head;
    private static Icon _icon;
    private static MemoryStream _iconStream;

    private static Bitmap LoadBitmap(string name)
    {
        using var s = typeof(Assets).Assembly.GetManifestResourceStream(name);
        if (s == null) return new Bitmap(8, 8);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        ms.Position = 0;
        using var img = Image.FromStream(ms);
        return new Bitmap(img);
    }

    public static Bitmap Hero => _hero ??= LoadBitmap("BeeClient.hero.png");
    public static Bitmap Head => _head ??= LoadBitmap("BeeClient.head.png");

    public static Icon AppIcon
    {
        get
        {
            if (_icon == null)
            {
                try
                {
                    var s = typeof(Assets).Assembly.GetManifestResourceStream("BeeClient.bee.ico");
                    _iconStream = new MemoryStream();
                    s!.CopyTo(_iconStream);
                    _iconStream.Position = 0;
                    _icon = new Icon(_iconStream);
                }
                catch
                {
                    _icon = SystemIcons.Application;
                }
            }
            return _icon;
        }
    }

    public static void DrawAvatar(Graphics g, RectangleF rect, float radius)
    {
        using var path = Gfx.RoundPath(rect, radius);
        var old = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        var fit = Gfx.Fit(rect, Head.Width, Head.Height, true);
        Gfx.DrawImageSmooth(g, Head, fit);
        g.Clip = old;
    }
}
