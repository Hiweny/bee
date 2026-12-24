namespace BeeClient;

public sealed class AccountForm : Form
{
    private readonly SessionData _session;
    private readonly UserProfile _profile;
    private readonly PillButton _btnLogout;
    private readonly PillButton _btnClose;
    private RectangleF _hitClose;

    public bool LogoutRequested { get; private set; }

    public AccountForm(SessionData session, UserProfile profile)
    {
        _session = session;
        _profile = profile;
        Text = "账户与会员";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
        KeyPreview = true;

        _btnLogout = new PillButton { Text = "退出登录", Style = BeeButtonStyle.Danger };
        _btnClose = new PillButton { Text = "关 闭", Style = BeeButtonStyle.Primary };
        _btnLogout.Click += (_, _) =>
        {
            LogoutRequested = true;
            DialogResult = DialogResult.OK;
            Close();
        };
        _btnClose.Click += (_, _) => Close();
        Controls.Add(_btnLogout);
        Controls.Add(_btnClose);
    }

    private float S => DeviceDpi / 96f;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        float s = S;
        ClientSize = new Size((int)(420 * s), (int)(420 * s));
        LayoutUi();
        Theme.Changed += OnThemeChanged;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Theme.Changed -= OnThemeChanged;
        base.OnFormClosed(e);
    }

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) { BeginInvoke(new Action(OnThemeChanged)); return; }
            BackColor = Theme.Surface;
            _btnLogout.Invalidate();
            _btnClose.Invalidate();
            Invalidate();
        }
        catch { }
    }

    private void LayoutUi()
    {
        float s = S;
        int W = ClientSize.Width, H = ClientSize.Height;
        int bw = (W - (int)(48 * s)) / 2;
        _btnLogout.Font = Gfx.FontPx(14 * s, FontStyle.Bold);
        _btnClose.Font = Gfx.FontPx(14 * s, FontStyle.Bold);
        _btnLogout.SetBounds((int)(24 * s), H - (int)(74 * s), bw, (int)(46 * s));
        _btnClose.SetBounds((int)(24 * s) + bw + (int)(12 * s), H - (int)(74 * s), bw, (int)(46 * s));
        try
        {
            using var path = Gfx.RoundPath(new RectangleF(0, 0, W, H), 18 * s);
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }
        catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutUi();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_hitClose.Contains(e.Location)) Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.SetQuality(g);
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        Gfx.FillRound(g, Theme.Surface, new RectangleF(0, 0, W, H), 18 * s);
        Gfx.DrawRound(g, Theme.Border, new RectangleF(0.6f, 0.6f, W - 1.2f, H - 1.2f), 18 * s, 1.4f * s);

        // close
        _hitClose = new RectangleF(W - 44 * s, 16 * s, 32 * s, 32 * s);
        Gfx.FillRound(g, Theme.Surface2, _hitClose, 9 * s);
        using (var pen = new Pen(Theme.Muted, 1.8f * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
        {
            float cx = _hitClose.X + 16 * s, cy = _hitClose.Y + 16 * s;
            g.DrawLine(pen, cx - 5 * s, cy - 5 * s, cx + 5 * s, cy + 5 * s);
            g.DrawLine(pen, cx + 5 * s, cy - 5 * s, cx - 5 * s, cy + 5 * s);
        }

        // avatar + account
        var av = new RectangleF(24 * s, 24 * s, 62 * s, 62 * s);
        Gfx.FillRound(g, Theme.Surface2, new RectangleF(av.X - 2 * s, av.Y - 2 * s, av.Width + 4 * s, av.Height + 4 * s), 19 * s);
        Assets.DrawAvatar(g, av, 16 * s);
        Gfx.DrawRound(g, Theme.Border, new RectangleF(av.X - 2 * s, av.Y - 2 * s, av.Width + 4 * s, av.Height + 4 * s), 19 * s, 1.2f * s);

        using (var f = Gfx.FontPx(20 * s, FontStyle.Bold))
            Gfx.DrawText(g, string.IsNullOrEmpty(_session.Account) ? "未登录" : _session.Account, f, Theme.Text,
                new RectangleF(100 * s, 26 * s, W - 150 * s, 28 * s), StringAlignment.Near);
        string lvl = string.IsNullOrEmpty(_session.LevelName) ? "普通用户" : _session.LevelName;
        using (var f = Gfx.FontPx(11.5f * s, FontStyle.Bold))
        {
            float tw = 0;
            try { tw = g.MeasureString(lvl, f).Width; } catch { tw = 68 * s; }
            var br = new RectangleF(100 * s, 58 * s, Math.Max(68 * s, tw + 20 * s), 24 * s);
            Gfx.FillRound(g, Gfx.A(Theme.Accent, Theme.Dark ? 44 : 70), br, 12 * s);
            Gfx.DrawText(g, lvl, f, Theme.Dark ? Theme.Accent : Theme.AccentInk, br);
        }

        // info rows
        float y = 112 * s;
        DrawRow(g, "账号", _session.Account, ref y);
        DrawRow(g, "会员等级", lvl, ref y);
        string exp = "—";
        if (_session.EndTime > 0)
        {
            try { exp = DateTimeOffset.FromUnixTimeSeconds(_session.EndTime).ToLocalTime().ToString("yyyy-MM-dd HH:mm"); } catch { }
        }
        DrawRow(g, "会员到期", exp, ref y);
        string state = _session.EndTime > DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? "有效期内" : "已到期";
        DrawRow(g, "账户状态", state, ref y);

        using (var f = Gfx.FontPx(10.5f * s))
            Gfx.DrawText(g, "登录状态已加密保存在本机 · 凭证失效会自动静默续期", f, Theme.Muted,
                new RectangleF(24 * s, H - 98 * s, W - 48 * s, 18 * s));
    }

    private void DrawRow(Graphics g, string k, string v, ref float y)
    {
        float s = S, W = ClientSize.Width;
        using (var f = Gfx.FontPx(12 * s))
            Gfx.DrawText(g, k, f, Theme.Muted, new RectangleF(28 * s, y, 110 * s, 30 * s), StringAlignment.Near);
        using (var f = Gfx.FontPx(13 * s, FontStyle.Bold))
            Gfx.DrawText(g, string.IsNullOrEmpty(v) ? "—" : v, f, Theme.Text, new RectangleF(130 * s, y, W - 156 * s, 30 * s), StringAlignment.Near);
        using (var pen = new Pen(Theme.Border, 1f * s))
            g.DrawLine(pen, 28 * s, y + 34 * s, W - 28 * s, y + 34 * s);
        y += 44 * s;
    }
}
