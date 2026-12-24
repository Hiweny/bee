using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace BeeClient;

public sealed class NodePickerForm : Form
{
    private sealed class Row
    {
        public bool Header;
        public string Text = "";
        public NodeItem Node;
        public bool Enabled = true;
    }

    private readonly SessionData _session;
    private readonly ApiClient _api;
    private readonly Action<NodeItem> _onPick;
    private readonly ListBox _list;
    private readonly PillButton _btnRefresh;
    private readonly List<Row> _rows = new();
    private bool _refreshing;
    private string _status = "";
    private RectangleF _hitClose;

    public NodePickerForm(SessionData session, ApiClient api, Action<NodeItem> onPick)
    {
        _session = session;
        _api = api;
        _onPick = onPick;
        Text = "选择线路";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
        KeyPreview = true;

        _list = new ListBox
        {
            DrawMode = DrawMode.OwnerDrawVariable,
            BorderStyle = BorderStyle.None,
            IntegralHeight = false,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            TabStop = true,
        };
        _list.MeasureItem += OnMeasureItem;
        _list.DrawItem += OnDrawItem;
        _list.MouseClick += (_, e) =>
        {
            int idx = _list.IndexFromPoint(e.Location);
            PickIndex(idx);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { PickIndex(_list.SelectedIndex); e.Handled = true; }
        };
        Controls.Add(_list);

        _btnRefresh = new PillButton { Text = "刷新", Style = BeeButtonStyle.Secondary };
        _btnRefresh.Click += async (_, _) => await RefreshAsync();
        Controls.Add(_btnRefresh);

        BuildRows();
    }

    private float S => DeviceDpi / 96f;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string subApp, string subId);

    private void ApplyScrollTheme()
    {
        try
        {
            if (_list.IsHandleCreated)
                SetWindowTheme(_list.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyScrollTheme();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        float s = S;
        ClientSize = new Size((int)(430 * s), (int)(600 * s));
        LayoutUi();
        ApplyScrollTheme();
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
            _list.BackColor = Theme.Surface;
            _list.ForeColor = Theme.Text;
            ApplyScrollTheme();
            _list.Invalidate();
            _btnRefresh.Invalidate();
            Invalidate();
        }
        catch { }
    }

    private void LayoutUi()
    {
        float s = S;
        int W = ClientSize.Width, H = ClientSize.Height;
        _list.SetBounds((int)(14 * s), (int)(74 * s), W - (int)(28 * s), H - (int)(74 * s) - (int)(34 * s));
        _list.ItemHeight = (int)(52 * s);
        _btnRefresh.Font = Gfx.FontPx(12.5f * s, FontStyle.Bold);
        _btnRefresh.SetBounds(W - (int)(46 * s) - (int)(8 * s) - (int)(78 * s), (int)(16 * s), (int)(78 * s), (int)(34 * s));
        try
        {
            float rad = 18 * s;
            using var path = Gfx.RoundPath(new RectangleF(0, 0, W, H), rad);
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

    private void BuildRows()
    {
        _rows.Clear();
        foreach (var reg in _session.Regions)
        {
            _rows.Add(new Row { Header = true, Text = reg.Name });
            foreach (var n in reg.Nodes)
                _rows.Add(new Row { Text = n.Name, Node = n, Enabled = n.Enable != 0 });
        }
        if (_rows.Count == 0)
            _rows.Add(new Row { Header = true, Text = string.IsNullOrEmpty(_status) ? "暂无线路，请点击刷新" : _status });
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var r in _rows) _list.Items.Add(r);
        _list.EndUpdate();
        _list.Invalidate();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        _btnRefresh.Enabled = false;
        _btnRefresh.Text = "刷新中...";
        _status = "";
        Invalidate();
        try
        {
            await _api.FetchRegionsAsync(_session);
            SessionStore.SaveSession(_session);
            BuildRows();
            _status = "已更新";
        }
        catch (Exception ex)
        {
            _status = ex.Message;
            if (_session.Regions.Count == 0) BuildRows();
        }
        finally
        {
            _refreshing = false;
            if (!IsDisposed)
            {
                _btnRefresh.Enabled = true;
                _btnRefresh.Text = "刷新";
                Invalidate();
            }
        }
    }

    private void PickIndex(int idx)
    {
        if (idx < 0 || idx >= _rows.Count) return;
        var row = _rows[idx];
        if (row.Header || row.Node == null) return;
        if (!row.Enabled)
        {
            _status = string.IsNullOrEmpty(row.Node.EnableDesc) ? "该线路当前不可用" : row.Node.EnableDesc;
            Invalidate();
            return;
        }
        _onPick(row.Node);
        Close();
    }

    private void OnMeasureItem(object sender, MeasureItemEventArgs e)
    {
        float s = S;
        if (e.Index < 0 || e.Index >= _rows.Count) { e.ItemHeight = (int)(52 * s); return; }
        e.ItemHeight = (int)((_rows[e.Index].Header ? 36 : 52) * s);
    }

    private void OnDrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _rows.Count) return;
        var g = e.Graphics;
        Gfx.SetQuality(g);
        float s = S;
        var row = _rows[e.Index];
        using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, e.Bounds);
        var b = new RectangleF(e.Bounds.X + 8 * s, e.Bounds.Y + 2 * s, e.Bounds.Width - 16 * s, e.Bounds.Height - 4 * s);
        if (row.Header)
        {
            Gfx.FillRound(g, Gfx.A(Theme.Accent, Theme.Dark ? 220 : 255), new RectangleF(b.X + 4 * s, b.Y + b.Height / 2 - 7 * s, 3.5f * s, 14 * s), 2 * s);
            using var f = Gfx.FontPx(12f * s, FontStyle.Bold);
            Gfx.DrawText(g, row.Text, f, Theme.Muted, new RectangleF(b.X + 16 * s, b.Y, b.Width - 16 * s, b.Height), StringAlignment.Near);
            return;
        }
        bool selected = row.Node != null && row.Node.Id == _session.NodeId;
        if (selected) Gfx.FillRound(g, Gfx.A(Theme.Accent, Theme.Dark ? 36 : 50), b, 12 * s);
        if ((e.State & DrawItemState.Selected) != 0 && !selected)
            Gfx.FillRound(g, Theme.Surface2, b, 12 * s);
        using (var f = Gfx.FontPx(13.5f * s, selected ? FontStyle.Bold : FontStyle.Regular))
        {
            Color c = row.Enabled ? Theme.Text : Theme.Muted;
            string label = row.Text + (row.Enabled ? "" : "  （未开通）");
            Gfx.DrawText(g, label, f, c, new RectangleF(b.X + 18 * s, b.Y, b.Width - 68 * s, b.Height), StringAlignment.Near);
        }
        if (selected)
        {
            // check mark
            using var pen = new Pen(Theme.Dark ? Theme.Accent : Color.FromArgb(210, 170, 0), 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float cx = b.Right - 22 * s, cy = b.Y + b.Height / 2f;
            g.DrawLines(pen, new[]
            {
                new PointF(cx - 5 * s, cy),
                new PointF(cx - 1.5f * s, cy + 4 * s),
                new PointF(cx + 6 * s, cy - 4 * s),
            });
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.SetQuality(g);
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        Gfx.FillRound(g, Theme.Surface, new RectangleF(0, 0, W, H), 18 * s);
        Gfx.DrawRound(g, Theme.Border, new RectangleF(0.6f, 0.6f, W - 1.2f, H - 1.2f), 18 * s, 1.4f * s);
        using (var f = Gfx.FontPx(18 * s, FontStyle.Bold))
            Gfx.DrawText(g, "选择线路", f, Theme.Text, new RectangleF(24 * s, 18 * s, 180 * s, 32 * s), StringAlignment.Near);
        if (!string.IsNullOrEmpty(_status) && !_refreshing)
        {
            using var f = Gfx.FontPx(11 * s);
            float bw = W - 24 * s - 250 * s;
            if (bw > 60 * s)
                Gfx.DrawText(g, _status, f, Theme.Muted, new RectangleF(24 * s, 48 * s, bw, 20 * s), StringAlignment.Near);
        }
        // close button
        _hitClose = new RectangleF(W - 44 * s, 16 * s, 32 * s, 32 * s);
        Gfx.FillRound(g, Theme.Surface2, _hitClose, 9 * s);
        using (var pen = new Pen(Theme.Muted, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float cx = _hitClose.X + 16 * s, cy = _hitClose.Y + 16 * s;
            g.DrawLine(pen, cx - 5 * s, cy - 5 * s, cx + 5 * s, cy + 5 * s);
            g.DrawLine(pen, cx + 5 * s, cy - 5 * s, cx - 5 * s, cy + 5 * s);
        }
        using (var f = Gfx.FontPx(10.5f * s))
            Gfx.DrawText(g, "双击或回车选择线路 · Esc 关闭", f, Theme.Muted, new RectangleF(20 * s, H - 26 * s, W - 40 * s, 18 * s));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_hitClose.Contains(e.Location)) Close();
    }
}
