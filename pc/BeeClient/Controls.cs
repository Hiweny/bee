using System.Drawing.Drawing2D;

namespace BeeClient;

public sealed class RoundedTextBox : Control
{
    private readonly TextBox _box;
    private bool _focused;

    public event EventHandler Submit;

    public RoundedTextBox()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Surface2;
        _box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            AutoSize = false,
            BackColor = Theme.Surface2,
            ForeColor = Theme.Text,
            TabIndex = 0,
        };
        _box.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _box.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        _box.TextChanged += (_, _) => Invalidate();
        _box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Submit?.Invoke(this, EventArgs.Empty);
            }
        };
        Controls.Add(_box);
    }

    public string TextValue
    {
        get => _box.Text;
        set => _box.Text = value ?? "";
    }

    public string Placeholder
    {
        get => _box.PlaceholderText;
        set => _box.PlaceholderText = value ?? "";
    }

    public bool Password
    {
        get => _box.UseSystemPasswordChar;
        set => _box.UseSystemPasswordChar = value;
    }

    public void SetFontSize(float pixel)
    {
        _box.Font = Gfx.FontPx(pixel);
        LayoutBox();
    }

    public void ApplyTheme()
    {
        BackColor = Theme.Surface2;
        _box.BackColor = Theme.Surface2;
        _box.ForeColor = Theme.Text;
        Invalidate();
    }

    public void FocusBox()
    {
        _box.Focus();
        _box.SelectAll();
    }

    private void LayoutBox()
    {
        float s = Gfx.S(this);
        int padX = (int)(16 * s);
        int h = _box.PreferredHeight;
        _box.SetBounds(padX, Math.Max(0, (Height - h) / 2), Math.Max(10, Width - padX * 2), h);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutBox();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _box.Enabled = Enabled;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.SetQuality(g);
        float s = Gfx.S(this);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float rad = Math.Min(14 * s, Height / 2f);
        Color fill = Theme.Surface2;
        Gfx.FillRound(g, fill, r, rad);
        Color border = _focused ? Theme.Accent : Theme.Border;
        Gfx.DrawRound(g, border, r, rad, _focused ? 2f : 1.2f * s);
    }
}

public enum BeeButtonStyle
{
    Primary,
    Secondary,
    Danger,
}

public sealed class PillButton : Control
{
    private bool _hover, _down;

    public BeeButtonStyle Style { get; set; } = BeeButtonStyle.Primary;

    public PillButton()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        Font = Gfx.FontPx(14.5f, FontStyle.Bold);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.SetQuality(g);
        float s = Gfx.S(this);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float rad = Math.Min(Height / 2f, 16 * s);
        Color c1, c2, ink, border = Color.Empty;
        if (Style == BeeButtonStyle.Primary)
        {
            c1 = Theme.Dark ? Color.FromArgb(255, 228, 40) : Color.FromArgb(255, 222, 0);
            c2 = Theme.Dark ? Color.FromArgb(240, 198, 0) : Color.FromArgb(245, 205, 0);
            ink = Theme.AccentInk;
        }
        else if (Style == BeeButtonStyle.Danger)
        {
            c1 = Color.FromArgb(244, 63, 94);
            c2 = Color.FromArgb(225, 45, 78);
            ink = Color.White;
        }
        else
        {
            c1 = Theme.Surface2;
            c2 = Theme.Surface2;
            ink = Theme.Text;
            border = Theme.Border;
        }
        if (!Enabled)
        {
            c1 = Theme.Dark ? Color.FromArgb(52, 60, 84) : Color.FromArgb(226, 230, 240);
            c2 = c1;
            ink = Theme.Muted;
        }
        else if (_down)
        {
            c1 = Darken(c1, 0.90f);
            c2 = Darken(c2, 0.90f);
        }
        else if (_hover)
        {
            c1 = Lighten(c1, 0.08f);
            c2 = Lighten(c2, 0.08f);
        }
        using (var path = Gfx.RoundPath(r, rad))
        using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width + 1, Height + 1), c1, c2, 90f))
        {
            g.FillPath(b, path);
            if (border != Color.Empty)
            {
                using var pen = new Pen(border, 1.2f * s);
                g.DrawPath(pen, path);
            }
        }
        using var f = Gfx.FontPx(Font.Size > 0 ? Font.Size : 14.5f * s, FontStyle.Bold);
        Gfx.DrawText(g, Text, f, ink, new RectangleF(0, 0, Width, Height));
    }

    private static Color Lighten(Color c, float f)
    {
        return Color.FromArgb(c.A,
            (int)Math.Min(255, c.R + (255 - c.R) * f),
            (int)Math.Min(255, c.G + (255 - c.G) * f),
            (int)Math.Min(255, c.B + (255 - c.B) * f));
    }

    private static Color Darken(Color c, float f)
    {
        return Color.FromArgb(c.A, (int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
    }
}
