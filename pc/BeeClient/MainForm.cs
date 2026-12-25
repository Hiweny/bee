using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BeeClient;

public sealed class MainForm : Form
{
    private enum UiView { Boot, Login, Main }

    private readonly SessionData _session;
    private AppSettings _settings;
    private readonly ApiClient _api = new();
    private readonly XrayManager _xray = new();
    private UserProfile _profile;

    private UiView _view = UiView.Boot;
    private bool _initialized;
    private bool _loggingIn;
    private bool _loadingNodes;
    private bool _connecting;
    private bool _connected;
    private bool _profileBusy;
    private int _connGen;
    private int _watchTick;
    private bool _probing;

    private string _loginError = "";
    private string _toast = "";
    private bool _toastError;
    private string _hover = "";

    private float _knobT;
    private bool _knobOn;
    private float _spinAngle;
    private int _tickCount;

    private readonly RoundedTextBox _txtAccount;
    private readonly RoundedTextBox _txtPwd;
    private readonly PillButton _btnLogin;

    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _toastTimer = new() { Interval = 5200 };
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = 60_000 };
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 3_000 };

    // hit rectangles (client pixels)
    private RectangleF _hitMin, _hitMax, _hitClose, _hitTheme, _hitThemeLogin, _hitAccount, _hitRefresh, _hitToggle, _hitBar, _hitToast;

    private const int HTCLIENT = 1, HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
        HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    private float S => DeviceDpi / 96f;

    public MainForm()
    {
        _settings = SessionStore.LoadSettings();
        Theme.Init(_settings);
        _session = SessionStore.LoadSession();

        Text = "bee";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Page;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        KeyPreview = true;
        try { Icon = Assets.AppIcon; } catch { }

        _txtAccount = new RoundedTextBox { Placeholder = "请输入账号", Visible = false };
        _txtPwd = new RoundedTextBox { Placeholder = "请输入密码", Password = true, Visible = false };
        _btnLogin = new PillButton { Text = "登录", Visible = false, Style = BeeButtonStyle.Primary };

        Controls.Add(_txtAccount);
        Controls.Add(_txtPwd);
        Controls.Add(_btnLogin);

        _txtAccount.Submit += (_, _) => _ = DoLoginAsync();
        _txtPwd.Submit += (_, _) => _ = DoLoginAsync();
        _btnLogin.Click += (_, _) => _ = DoLoginAsync();

        Theme.Changed += OnThemeChanged;
        _xray.StateChanged += OnXrayStateChanged;

        _animTimer.Tick += (_, _) => OnAnimTick();
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast = ""; Invalidate(); };
        _pollTimer.Tick += (_, _) => OnPollTick();
        _watchTimer.Tick += (_, _) => OnWatchTick();
    }

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) { BeginInvoke(new Action(OnThemeChanged)); return; }
            BackColor = Theme.Page;
            _txtAccount.ApplyTheme();
            _txtPwd.ApplyTheme();
            _btnLogin.Invalidate();
            Invalidate();
        }
        catch { }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW (borderless shadow)
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
        }
        catch { }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_initialized) return;
        _initialized = true;
        float s = S;
        MinimumSize = new Size((int)(420 * s), (int)(640 * s));
        ClientSize = new Size((int)(510 * s), (int)(770 * s));
        MaximizedBounds = Screen.FromControl(this).WorkingArea;

        TryGetFormIcon();
    }

    private void TryGetFormIcon()
    {
        try { Icon = Assets.AppIcon; } catch { }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Theme.Refresh();
        try { XrayManager.RestoreSystemProxy(); } catch { }
        _pollTimer.Start();
        _watchTimer.Start();
        if (!string.IsNullOrEmpty(_session.Account) && !string.IsNullOrEmpty(_session.Password))
        {
            _profile = new UserProfile
            {
                Account = _session.Account,
                Level = _session.Level,
                LevelName = _session.LevelName,
                EndTime = _session.EndTime,
                Unlimit = _session.Unlimit,
            };
            SetView(UiView.Main);
            _ = StartupSyncAsync();
        }
        else
        {
            _loginAccount = _session.Account;
            _loginError = "";
            SetView(UiView.Login);
        }
    }

    private string _loginAccount = "";

    private void SetView(UiView v)
    {
        _view = v;
        bool login = v == UiView.Login;
        _txtAccount.Visible = login;
        _txtPwd.Visible = login;
        _btnLogin.Visible = login;
        if (login)
        {
            _txtAccount.TextValue = _loginAccount;
            _txtPwd.TextValue = "";
            _btnLogin.Enabled = !_loggingIn;
            _btnLogin.Text = _loggingIn ? "登录中..." : "登录";
            LayoutLoginControls();
        }
        Invalidate();
    }

    /* ------------------------------------------------------------------ */
    /* geometry helpers                                                    */
    /* ------------------------------------------------------------------ */

    private void WindowButtonRects(out RectangleF min, out RectangleF max, out RectangleF close)
    {
        float s = S, W = ClientSize.Width;
        float bw = 40 * s, bh = 34 * s;
        float y = 5 * s;
        close = new RectangleF(W - 6 * s - bw, y, bw, bh);
        max = new RectangleF(close.X - bw, y, bw, bh);
        min = new RectangleF(max.X - bw, y, bw, bh);
    }

    private RectangleF LoginCardRect()
    {
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        bool wide = W >= 780 * s;
        float cw = Math.Min(W - 48 * s, 372 * s);
        float ch = 470 * s;
        float cx = wide ? 64 * s : (W - cw) / 2f;
        float cy = Math.Max(68 * s, (H - ch) / 2f);
        return new RectangleF(cx, cy, cw, ch);
    }

    private void LayoutLoginControls()
    {
        if (_view != UiView.Login) return;
        float s = S;
        var card = LoginCardRect();
        int pad = (int)(30 * s);
        int x = (int)card.X + pad;
        int w = (int)card.Width - pad * 2;
        int hBox = (int)(50 * s);
        _txtAccount.SetBounds(x, (int)(card.Y + 206 * s), w, hBox);
        _txtPwd.SetBounds(x, (int)(card.Y + 270 * s), w, hBox);
        _btnLogin.SetBounds(x, (int)(card.Y + 338 * s), w, (int)(48 * s));
        _txtAccount.SetFontSize(14.5f * s);
        _txtPwd.SetFontSize(14.5f * s);
        _btnLogin.Font = Gfx.FontPx(15.5f * s, FontStyle.Bold);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_view == UiView.Login) LayoutLoginControls();
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        try
        {
            float s = S;
            MinimumSize = new Size((int)(420 * s), (int)(640 * s));
            if (_view == UiView.Login) LayoutLoginControls();
            Invalidate();
        }
        catch { }
    }

    protected override void OnResizeBegin(EventArgs e) { base.OnResizeBegin(e); }

    /* ------------------------------------------------------------------ */
    /* window chrome / hit test                                            */
    /* ------------------------------------------------------------------ */

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result.ToInt32() == HTCLIENT) // WM_NCHITTEST
        {
            try
            {
                long lp = m.LParam.ToInt64();
                int sx = unchecked((short)(lp & 0xffff));
                int sy = unchecked((short)((lp >> 16) & 0xffff));
                var p = PointToClient(new Point(sx, sy));
                float s = S;
                if (WindowState != FormWindowState.Maximized)
                {
                    int b = (int)Math.Max(5, 6 * s);
                    bool left = p.X < b, right = p.X >= ClientSize.Width - b;
                    bool top = p.Y < b, bottom = p.Y >= ClientSize.Height - b;
                    int hit = 0;
                    if (top && left) hit = HTTOPLEFT;
                    else if (top && right) hit = HTTOPRIGHT;
                    else if (bottom && left) hit = HTBOTTOMLEFT;
                    else if (bottom && right) hit = HTBOTTOMRIGHT;
                    else if (left) hit = HTLEFT;
                    else if (right) hit = HTRIGHT;
                    else if (top) hit = HTTOP;
                    else if (bottom) hit = HTBOTTOM;
                    if (hit != 0)
                    {
                        m.Result = (IntPtr)hit;
                        return;
                    }
                }
                WindowButtonRects(out var rMin, out var rMax, out var rClose);
                var pf = new PointF(p.X, p.Y);
                if (rMin.Contains(pf) || rMax.Contains(pf) || rClose.Contains(pf)) return;
                if (_view == UiView.Login && _hitThemeLogin.Contains(pf)) return;
                if (p.Y < 44 * s) m.Result = (IntPtr)HTCAPTION;
            }
            catch { }
        }
    }

    private void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Maximized)
        {
            WindowState = FormWindowState.Normal;
        }
        else
        {
            try { MaximizedBounds = Screen.FromControl(this).WorkingArea; } catch { }
            WindowState = FormWindowState.Maximized;
        }
    }

    /* ------------------------------------------------------------------ */
    /* mouse                                                               */
    /* ------------------------------------------------------------------ */

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = new PointF(e.X, e.Y);
        string hover = "";
        if (_view == UiView.Main)
        {
            if (_hitToggle.Contains(p)) hover = "toggle";
            else if (_hitBar.Contains(p)) hover = "bar";
            else if (_hitTheme.Contains(p)) hover = "theme";
            else if (_hitRefresh.Contains(p)) hover = "refresh";
            else if (_hitAccount.Contains(p)) hover = "account";
        }
        else if (_view == UiView.Login)
        {
            if (_hitThemeLogin.Contains(p)) hover = "themeL";
        }
        if (_hitMin.Contains(p)) hover = "min";
        else if (_hitMax.Contains(p)) hover = "max";
        else if (_hitClose.Contains(p)) hover = "close";
        if (hover != _hover)
        {
            _hover = hover;
            Cursor = string.IsNullOrEmpty(hover) ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != "") { _hover = ""; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = new PointF(e.X, e.Y);
        if (_hitMin.Contains(p)) { WindowState = FormWindowState.Minimized; return; }
        if (_hitMax.Contains(p)) { ToggleMaximize(); return; }
        if (_hitClose.Contains(p)) { Close(); return; }

        if (_view == UiView.Main)
        {
            if (!string.IsNullOrEmpty(_toast) && _hitToast.Contains(p)) { _toast = ""; Invalidate(); return; }
            if (_hitTheme.Contains(p)) { CycleTheme(); return; }
            if (_hitAccount.Contains(p)) { OpenAccountDialog(); return; }
            if (_hitRefresh.Contains(p)) { _ = RefreshDataAsync(); return; }
            if (_hitToggle.Contains(p)) { OnToggleClicked(); return; }
            if (_hitBar.Contains(p)) { OpenNodePicker(); return; }
        }
        else if (_view == UiView.Login)
        {
            if (_hitThemeLogin.Contains(p)) { CycleTheme(); return; }
        }
    }

    private void CycleTheme()
    {
        string next = _settings.ThemeMode switch
        {
            "system" => "dark",
            "dark" => "light",
            _ => "system",
        };
        _settings.ThemeMode = next;
        Theme.SetOverride(next == "dark" ? true : next == "light" ? false : null);
        _settings = SessionStore.LoadSettings();
        Invalidate();
    }

    /* ------------------------------------------------------------------ */
    /* auth / data flows                                                   */
    /* ------------------------------------------------------------------ */

    private void SetToast(string msg, bool error)
    {
        if (IsDisposed) return;
        _toast = msg ?? "";
        _toastError = error;
        _toastTimer.Stop();
        if (!string.IsNullOrEmpty(_toast)) _toastTimer.Start();
        Invalidate();
    }

    private async Task DoLoginAsync()
    {
        if (_loggingIn) return;
        string acc = _txtAccount.TextValue.Trim();
        string pwd = _txtPwd.TextValue;
        if (acc.Length == 0) { _loginError = "请输入账号"; Invalidate(); return; }
        if (pwd.Length == 0) { _loginError = "请输入密码"; Invalidate(); return; }
        _loggingIn = true;
        _loginError = "";
        _btnLogin.Enabled = false;
        _btnLogin.Text = "登录中...";
        Invalidate();
        try
        {
            _session.Account = acc;
            _session.Password = pwd;
            await _api.LoginAsync(_session, acc, pwd);
            try { _profile = await _api.RefreshProfileAsync(_session); } catch { }
            try { await _api.FetchRegionsAsync(_session); } catch { }
            EnsureSelectedNode();
            _session.AutoConnect = false;
            SessionStore.SaveSession(_session);
            _loggingIn = false;
            _btnLogin.Text = "登录";
            _btnLogin.Enabled = true;
            _loginAccount = acc;
            SetView(UiView.Main);
            if (_session.Regions.Count == 0) { _ = RefreshDataAsync(); }
        }
        catch (Exception ex)
        {
            _loggingIn = false;
            _btnLogin.Enabled = true;
            _btnLogin.Text = "登录";
            _loginError = ex.Message;
            Invalidate();
        }
    }

    private async Task StartupSyncAsync()
    {
        try
        {
            await SyncSessionAsync();
            SessionStore.SaveSession(_session);
            if (_session.AutoConnect && !_connected && !_connecting)
            {
                _ = StartConnectionAsync();
            }
        }
        catch (Exception ex)
        {
            if (string.IsNullOrEmpty(_session.Token))
            {
                _loginAccount = _session.Account;
                _loginError = ex.Message;
                SetView(UiView.Login);
            }
            else
            {
                SetToast(ex.Message, true);
            }
        }
        Invalidate();
    }

    private async Task SyncSessionAsync()
    {
        try
        {
            _profile = await _api.RefreshProfileAsync(_session);
        }
        catch (TokenExpiredException)
        {
            await _api.LoginAsync(_session, _session.Account, _session.Password);
            _profile = await _api.RefreshProfileAsync(_session);
        }
        catch (ApiException ex) when (ex.Code != 1003 && ex.Message.Contains("密码"))
        {
            throw;
        }
        if (_session.Regions.Count == 0)
        {
            try { await _api.FetchRegionsAsync(_session); } catch { }
        }
        EnsureSelectedNode();
    }

    private async Task RefreshDataAsync()
    {
        if (_loadingNodes) return;
        _loadingNodes = true;
        Invalidate();
        try
        {
            try { _profile = await _api.RefreshProfileAsync(_session); }
            catch (TokenExpiredException)
            {
                await _api.LoginAsync(_session, _session.Account, _session.Password);
                _profile = await _api.RefreshProfileAsync(_session);
            }
            await _api.FetchRegionsAsync(_session);
            EnsureSelectedNode();
            SessionStore.SaveSession(_session);
            SetToast("线路列表已更新", false);
        }
        catch (Exception ex)
        {
            SetToast(ex.Message, true);
        }
        finally
        {
            _loadingNodes = false;
            Invalidate();
        }
    }

    private void EnsureRegionsAndSelection()
    {
        EnsureSelectedNode();
    }

    private void EnsureSelectedNode()
    {
        var found = SessionStore.FindNode(_session, _session.NodeId);
        if (found != null && found.Enable != 0)
        {
            _session.NodeName = found.Name;
            _session.AreaId = found.Id;
            return;
        }
        NodeItem pick = null;
        foreach (var r in _session.Regions)
        {
            foreach (var n in r.Nodes)
            {
                if (n.Enable != 0 && n.Id != 0) { pick = n; break; }
            }
            if (pick != null) break;
        }
        if (pick == null)
        {
            var (n, _) = SessionStore.FirstEnabledNode(_session);
            pick = n;
        }
        if (pick != null)
        {
            _session.NodeId = pick.Id;
            _session.AreaId = pick.Id;
            _session.NodeName = pick.Name;
        }
        else
        {
            _session.NodeId = -1;
            _session.AreaId = -1;
            _session.NodeName = "";
        }
    }

    private void OnToggleClicked()
    {
        if (_connecting) return;
        if (_connected) StopConnection();
        else _ = StartConnectionAsync();
    }

    private void StopConnection()
    {
        _connGen++;
        _probing = false;
        try { _xray.Stop(); } catch { }
        _connected = false;
        _session.AutoConnect = false;
        SessionStore.SaveSession(_session);
        StartAnim();
        Invalidate();
    }

    private List<NodeItem> BuildConnectCandidates()
    {
        var list = new List<NodeItem>();
        var selected = SessionStore.FindNode(_session, _session.NodeId);
        if (selected != null && selected.Enable != 0) list.Add(selected);
        string selectedRegion = null;
        if (selected != null)
        {
            foreach (var r in _session.Regions)
                if (r.Nodes.Any(n => n.Id == selected.Id)) { selectedRegion = r.Name; break; }
        }
        const int maxCandidates = 3;
        // 先优先挑选其它地区的线路，避免同一地区整体故障时备选也全部不可用
        foreach (var r in _session.Regions)
        {
            if (list.Count >= maxCandidates) break;
            if (selectedRegion != null && r.Name == selectedRegion) continue;
            foreach (var n in r.Nodes)
            {
                if (n.Enable == 0 || n.Id == 0) continue;
                if (list.Any(x => x.Id == n.Id)) continue;
                list.Add(n);
                break;
            }
        }
        if (list.Count < maxCandidates)
        {
            foreach (var r in _session.Regions)
            {
                foreach (var n in r.Nodes)
                {
                    if (list.Count >= maxCandidates) break;
                    if (n.Enable == 0 || n.Id == 0) continue;
                    if (list.Any(x => x.Id == n.Id)) continue;
                    list.Add(n);
                }
                if (list.Count >= maxCandidates) break;
            }
        }
        return list;
    }

    private async Task StartConnectionAsync()
    {
        if (_connecting || _connected) return;
        if (string.IsNullOrEmpty(_session.Token) || string.IsNullOrEmpty(_session.Account))
        {
            SetToast("请先登录账号", true);
            return;
        }
        _connecting = true;
        int gen = ++_connGen;
        _probing = false;
        _toast = "";
        StartAnim();
        Invalidate();
        try
        {
            if (_session.Regions.Count == 0)
            {
                try { await _api.FetchRegionsAsync(_session); } catch { }
            }
            EnsureSelectedNode();
            var candidates = BuildConnectCandidates();
            if (candidates.Count == 0) throw new ApiException("请先选择线路");

            for (int ci = 0; ci < candidates.Count; ci++)
            {
                if (gen != _connGen || IsDisposed) return;
                var item = candidates[ci];
                VmessNode node = null;
                Exception fetchErr = null;
                for (int attempt = 0; attempt < 2 && node == null; attempt++)
                {
                    try
                    {
                        node = await _api.FetchNodeAsync(_session, item.Id);
                    }
                    catch (DummyNodeException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        fetchErr = ex;
                        if (attempt == 0)
                        {
                            try { await _api.LoginAsync(_session, _session.Account, _session.Password); } catch { }
                        }
                    }
                }
                if (node == null)
                {
                    if (ci < candidates.Count - 1) continue;
                    throw fetchErr ?? new ApiException("节点配置获取失败");
                }

                try
                {
                    await _xray.StartAsync(node);
                    if (gen != _connGen || IsDisposed)
                    {
                        try { _xray.Stop(); } catch { }
                        return;
                    }
                    bool changed = _session.NodeId != item.Id;
                    _connected = true;
                    _watchTick = 0;
                    _session.AutoConnect = true;
                    _session.NodeName = item.Name;
                    _session.AreaId = item.Id;
                    _session.NodeId = item.Id;
                    SessionStore.SaveSession(_session);
                    if (changed) SetToast("已自动切换到可用线路：" + item.Name, false);
                    return;
                }
                catch (NodeUnreachableException ex)
                {
                    try { _xray.Stop(); } catch { }
                    if (ci < candidates.Count - 1) continue;
                    throw new NodeUnreachableException(ex.Message + "（已自动尝试 " + candidates.Count + " 条线路）");
                }
            }
        }
        catch (Exception ex)
        {
            _connected = false;
            _connGen++;
            try { _xray.Stop(); } catch { }
            SetToast("连接失败：" + ex.Message, true);
            if (!IsDisposed) ShowConnectError(ex);
        }
        finally
        {
            _connecting = false;
            if (!IsDisposed)
            {
                StartAnim();
                Invalidate();
            }
        }
    }

    private void ShowConnectError(Exception ex)
    {
        try
        {
            string tips;
            if (ex is NodeUnreachableException)
                tips = "已自动尝试多条线路仍无法连通。\n请点击底部线路栏更换其他地区后重试，并确认 Windows 系统时间准确。";
            else if (ex is DummyNodeException)
                tips = "服务器判定当前请求异常（未返回真实节点）。\n请先在 Windows 设置中同步系统时间，然后重启本程序重试。";
            else if (ex is CoreStartException)
                tips = "代理核心未能正常启动，常见原因是杀毒软件或 Windows 安全中心拦截。\n请将本程序加入信任列表后重试。";
            else
                tips = "请检查网络连接后重试。";
            string msg = "连接失败：" + ex.Message + "\n\n" + tips + "\n\n日志位置：%LOCALAPPDATA%\\bee\\core.log";
            MessageBox.Show(this, msg, "bee 连接失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch { }
    }

    private async Task ReconnectAsync()
    {
        _connGen++;
        _probing = false;
        try { _xray.Stop(); } catch { }
        _connected = false;
        _connecting = false;
        StartAnim();
        Invalidate();
        await StartConnectionAsync();
    }

    private void OnXrayStateChanged(string state)
    {
        if (state != "exited") return;
        try
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                if (!_connected) return;
                _connected = false;
                _connecting = false;
                _connGen++;
                _probing = false;
                _session.AutoConnect = false;
                SessionStore.SaveSession(_session);
                SetToast("代理核心意外退出，已自动恢复系统网络，请重新连接", true);
                StartAnim();
                Invalidate();
            }));
        }
        catch { }
    }

    private async void OnWatchTick()
    {
        if (_view != UiView.Main || !_connected || _connecting || IsDisposed) return;
        if (!_xray.IsRunning)
        {
            // 核心已退出（XrayManager 已还原系统代理），同步界面状态
            DropDeadConnection("代理核心已退出，已自动恢复系统网络，请重新连接");
            return;
        }
        if (_probing) return;
        if (++_watchTick < 4) return;
        _watchTick = 0;
        int gen = _connGen;
        _probing = true;
        bool ok = false;
        try { ok = await _xray.ProbeAsync(6500); } catch { }
        _probing = false;
        if (gen != _connGen)
        {
            // 探测期间连接已变化，忽略本次结果
            return;
        }
        if (!ok && _connected && !_connecting && !IsDisposed)
        {
            try { _xray.Stop(); } catch { }
            DropDeadConnection("节点连接已失效，已自动恢复系统网络，请重新连接或切换线路");
        }
    }

    private void DropDeadConnection(string message)
    {
        _connected = false;
        _connecting = false;
        _connGen++;
        _probing = false;
        _session.AutoConnect = false;
        SessionStore.SaveSession(_session);
        SetToast(message, true);
        StartAnim();
        Invalidate();
    }

    private async void OnPollTick()
    {
        _tickCount++;
        if (_view != UiView.Main) return;
        Invalidate();
        if (_tickCount % 5 != 0 || _profileBusy || _loggingIn || string.IsNullOrEmpty(_session.Account) || string.IsNullOrEmpty(_session.Password))
            return;
        _profileBusy = true;
        try
        {
            try { _profile = await _api.RefreshProfileAsync(_session); }
            catch (TokenExpiredException)
            {
                await _api.LoginAsync(_session, _session.Account, _session.Password);
                _profile = await _api.RefreshProfileAsync(_session);
            }
            SessionStore.SaveSession(_session);
            Invalidate();
        }
        catch { }
        finally { _profileBusy = false; }
    }

    /* ------------------------------------------------------------------ */
    /* animations                                                          */
    /* ------------------------------------------------------------------ */

    private void StartAnim()
    {
        _knobOn = _connected;
        if (!_animTimer.Enabled) _animTimer.Start();
    }

    private void OnAnimTick()
    {
        bool needs = false;
        float target = _connecting ? 0.5f : (_knobOn ? 1f : 0f);
        float diff = target - _knobT;
        if (Math.Abs(diff) > 0.01f)
        {
            _knobT += diff * 0.22f;
            needs = true;
        }
        else
        {
            _knobT = target;
        }
        if (_connecting)
        {
            _spinAngle = (_spinAngle + 13f) % 360f;
            needs = true;
        }
        if (needs) Invalidate();
        else if (!_connecting) _animTimer.Stop();
    }

    /* ------------------------------------------------------------------ */
    /* dialogs                                                             */
    /* ------------------------------------------------------------------ */

    private void OpenAccountDialog()
    {
        using var dlg = new AccountForm(_session, _profile);
        var res = dlg.ShowDialog(this);
        if (res == DialogResult.OK && dlg.LogoutRequested)
        {
            try { _xray.Stop(); } catch { }
            _connected = false;
            _connecting = false;
            _session.Token = "";
            _session.Password = "";
            _session.PasswordEnc = "";
            _session.AutoConnect = false;
            _session.NodeId = -1;
            _session.AreaId = -1;
            _session.NodeName = "";
            SessionStore.SaveSession(_session);
            _loginAccount = _session.Account;
            _loginError = "";
            SetView(UiView.Login);
        }
        Invalidate();
    }

    private void OpenNodePicker()
    {
        if (_connecting || _view != UiView.Main) return;
        using var dlg = new NodePickerForm(_session, _api, node =>
        {
            _session.NodeId = node.Id;
            _session.AreaId = node.Id;
            _session.NodeName = node.Name;
            SessionStore.SaveSession(_session);
            Invalidate();
            if (_connected) _ = ReconnectAsync();
        });
        dlg.ShowDialog(this);
        Invalidate();
    }

    /* ------------------------------------------------------------------ */
    /* painting                                                            */
    /* ------------------------------------------------------------------ */

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.SetQuality(g);
        try
        {
            WindowButtonRects(out _hitMin, out _hitMax, out _hitClose);
            if (_view == UiView.Login || _view == UiView.Boot) PaintLogin(g);
            else PaintMain(g);
            DrawWindowButtons(g);
            DrawToast(g);
        }
        catch
        {
            try { g.Clear(Theme.Page); } catch { }
        }
    }

    private void PaintBackground(Graphics g)
    {
        float W = ClientSize.Width, H = ClientSize.Height;
        using var lg = new LinearGradientBrush(new RectangleF(0, 0, W + 1, H + 1), Theme.Page, Theme.Page2, 90f);
        g.FillRectangle(lg, 0, 0, W, H);
    }

    private void DrawGlow(Graphics g, float cx, float cy, float radius, Color color)
    {
        try
        {
            using var path = new GraphicsPath();
            path.AddEllipse(cx - radius, cy - radius, radius * 2, radius * 2);
            using var pgb = new PathGradientBrush(path)
            {
                CenterColor = color,
            };
            var clear = Color.FromArgb(0, color);
            var sc = new Color[path.PointCount];
            for (int i = 0; i < sc.Length; i++) sc[i] = clear;
            pgb.SurroundColors = sc;
            g.FillPath(pgb, path);
        }
        catch { }
    }

    private void PaintLogin(Graphics g)
    {
        PaintBackground(g);
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        bool wide = W >= 780 * s;
        var card = LoginCardRect();

        // hero artwork
        if (wide)
        {
            float hh = H * 0.86f;
            float hw = hh * 0.7502f;
            float maxW = W - card.Right - 30 * s;
            if (hw > maxW) { hw = maxW; hh = hw / 0.7502f; }
            float hx = card.Right + (W - card.Right - hw) / 2f;
            DrawHeroAlpha(g, new RectangleF(hx, H - hh - 8 * s, hw, hh), 0.95f);
        }
        else
        {
            float hh = H * 0.72f;
            float hw = hh * 0.7502f;
            if (hw > W * 0.96f) { hw = W * 0.96f; hh = hw / 0.7502f; }
            DrawHeroAlpha(g, new RectangleF((W - hw) / 2f, H - hh + 10 * s, hw, hh), 0.16f);
        }

        // theme button on login
        float ts = 36 * s;
        _hitThemeLogin = new RectangleF(W - 3 * 40 * s - 12 * s - ts - 4 * s, 4 * s, ts, ts);
        DrawIconButton(g, _hitThemeLogin, IconKind.Theme, _hover == "themeL");

        // card shadow + body
        var shadow = new RectangleF(card.X, card.Y + 10 * s, card.Width, card.Height);
        Gfx.FillRound(g, Theme.Dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(26, 30, 50, 100), shadow, 26 * s);
        Gfx.FillRound(g, Theme.Surface, card, 26 * s);
        Gfx.DrawRound(g, Theme.Border, card, 26 * s, 1.2f * s);

        // avatar
        float av = 76 * s;
        var ar = new RectangleF(card.X + card.Width / 2f - av / 2f, card.Y + 34 * s, av, av);
        Gfx.FillRound(g, Theme.Dark ? Theme.Surface2 : Color.White, new RectangleF(ar.X - 3 * s, ar.Y - 3 * s, av + 6 * s, av + 6 * s), 24 * s);
        Assets.DrawAvatar(g, ar, 21 * s);
        Gfx.DrawRound(g, Theme.Border, new RectangleF(ar.X - 3 * s, ar.Y - 3 * s, av + 6 * s, av + 6 * s), 24 * s, 1.2f * s);

        using (var f = Gfx.FontPx(30 * s, FontStyle.Bold))
            Gfx.DrawText(g, "bee", f, Theme.Text, new RectangleF(card.X, card.Y + 116 * s, card.Width, 36 * s));
        using (var f = Gfx.FontPx(12.5f * s))
            Gfx.DrawText(g, "登录后即可连接 · 登录态自动保持", f, Theme.Muted, new RectangleF(card.X, card.Y + 154 * s, card.Width, 20 * s));

        using (var f = Gfx.FontPx(11.5f * s, FontStyle.Bold))
        {
            Gfx.DrawText(g, "账号", f, Theme.Muted, new RectangleF(card.X + 32 * s, card.Y + 184 * s, 120 * s, 20 * s), StringAlignment.Near);
            Gfx.DrawText(g, "密码", f, Theme.Muted, new RectangleF(card.X + 32 * s, card.Y + 248 * s, 120 * s, 20 * s), StringAlignment.Near);
        }

        if (_loggingIn)
        {
            using var f = Gfx.FontPx(11.5f * s);
            Gfx.DrawText(g, "正在验证账号…", f, Theme.Muted, new RectangleF(card.X, card.Y + 392 * s, card.Width, 22 * s));
        }
        else if (!string.IsNullOrEmpty(_loginError))
        {
            using var f = Gfx.FontPx(12 * s, FontStyle.Bold);
            Gfx.DrawText(g, _loginError, f, Theme.Pink, new RectangleF(card.X + 20 * s, card.Y + 390 * s, card.Width - 40 * s, 24 * s));
        }
        using (var f = Gfx.FontPx(10.5f * s))
            Gfx.DrawText(g, "账号密码仅加密保存在本机 · 不会上传到其它服务器", f, Theme.Muted,
                new RectangleF(card.X + 12 * s, card.Y + card.Height - 30 * s, card.Width - 24 * s, 18 * s));
    }

    private void DrawHeroAlpha(Graphics g, RectangleF dst, float alpha)
    {
        try
        {
            var attrs = new ImageAttributes();
            var cm = new ColorMatrix
            {
                Matrix00 = 1f,
                Matrix11 = 1f,
                Matrix22 = 1f,
                Matrix33 = alpha,
                Matrix44 = 1f,
            };
            attrs.SetColorMatrix(cm);
            var img = Assets.Hero;
            g.DrawImage(img, Rectangle.Round(dst), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attrs);
            attrs.Dispose();
        }
        catch { }
    }

    private void PaintMain(Graphics g)
    {
        PaintBackground(g);
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        bool wide = W >= 760 * s && W > H * 1.06f;
        float barH = 88 * s;
        float contentBottom = H - barH;

        // decorative glow
        float heroX, heroY, heroW, heroH;
        if (wide)
        {
            heroH = contentBottom * 0.88f;
            heroW = heroH * 0.7502f;
            float maxW = W * 0.50f;
            if (heroW > maxW) { heroW = maxW; heroH = heroW / 0.7502f; }
            heroX = W - heroW - 44 * s;
            heroY = contentBottom - heroH - 6 * s;
        }
        else
        {
            float top = 100 * s;
            heroH = contentBottom - top - 12 * s;
            heroW = heroH * 0.7502f;
            if (heroW > W * 0.98f) { heroW = W * 0.98f; heroH = heroW / 0.7502f; }
            heroX = (W - heroW) / 2f;
            heroY = top + (contentBottom - top - heroH) / 2f;
        }
        DrawGlow(g, heroX + heroW * 0.5f, heroY + heroH * 0.42f,
            Math.Max(heroW, heroH) * 0.48f, Theme.Dark ? Color.FromArgb(34, 255, 224, 0) : Color.FromArgb(26, 255, 224, 0));
        Gfx.DrawImageSmooth(g, Assets.Hero, new RectangleF(heroX, heroY, heroW, heroH));

        // header
        float hx = 18 * s, hy = 12 * s;
        var av = new RectangleF(hx, hy + 2 * s, 38 * s, 38 * s);
        Gfx.FillRound(g, Theme.Surface, new RectangleF(av.X - 2 * s, av.Y - 2 * s, av.Width + 4 * s, av.Height + 4 * s), 13 * s);
        Assets.DrawAvatar(g, av, 11 * s);
        Gfx.DrawRound(g, Theme.Border, new RectangleF(av.X - 2 * s, av.Y - 2 * s, av.Width + 4 * s, av.Height + 4 * s), 13 * s, 1.2f * s);

        using (var f = Gfx.FontPx(22 * s, FontStyle.Bold))
            Gfx.DrawText(g, "bee", f, Theme.Text, new RectangleF(66 * s, 9 * s, 120 * s, 28 * s), StringAlignment.Near);
        string status = _connecting ? "连接中…" : _connected ? "已连接" : "未连接";
        Color statusColor = _connecting ? Theme.Accent : _connected ? Theme.Green : Theme.Muted;
        float sy = 47 * s;
        Gfx.FillCircle(g, statusColor, 70 * s, sy, 3.6f * s);
        using (var f = Gfx.FontPx(11.5f * s, FontStyle.Bold))
        {
            Gfx.DrawText(g, status, f, statusColor, new RectangleF(79 * s, sy - 10 * s, 80 * s, 20 * s), StringAlignment.Near);
            float sw = 0;
            try { sw = g.MeasureString(status, f).Width; } catch { sw = 32 * s; }
            string info = $"· {_session.Account}" + (string.IsNullOrEmpty(_session.LevelName) ? "" : $"（{_session.LevelName}）");
            Gfx.DrawText(g, info, f, Theme.Muted, new RectangleF(79 * s + sw + 2 * s, sy - 10 * s, W * 0.55f, 20 * s), StringAlignment.Near);
        }

        // action icon buttons
        float ab = 40 * s, gap = 10 * s, ay = 52 * s;
        _hitTheme = new RectangleF(W - 18 * s - ab, ay, ab, ab);
        _hitRefresh = new RectangleF(_hitTheme.X - gap - ab, ay, ab, ab);
        _hitAccount = new RectangleF(_hitRefresh.X - gap - ab, ay, ab, ab);
        DrawIconButton(g, _hitAccount, IconKind.Crown, _hover == "account");
        DrawIconButton(g, _hitRefresh, IconKind.Refresh, _hover == "refresh");
        DrawIconButton(g, _hitTheme, IconKind.Theme, _hover == "theme");

        // toggle + VIP expiry
        float swW, swH, swX, swY, labW, labH, labX, labY;
        labH = 26 * s;
        if (wide)
        {
            float colX = 28 * s, colW = Math.Min(W * 0.44f, 380 * s);
            // desktop hero copy fills the left column above the toggle
            float ty = Math.Max(116 * s, contentBottom * 0.27f);
            Gfx.FillRound(g, Theme.Accent, new RectangleF(46 * s, ty - 18 * s, 28 * s, 4 * s), 2 * s);
            using (var tf = Gfx.FontPx(23 * s, FontStyle.Bold))
                Gfx.DrawText(g, "安全 · 稳定 · 极速", tf, Theme.Text, new RectangleF(44 * s, ty - 6 * s, colW + 120 * s, 38 * s), StringAlignment.Near);
            using (var tf = Gfx.FontPx(12.5f * s))
                Gfx.DrawText(g, "一键开启系统代理，登录状态自动保持", tf, Theme.Muted, new RectangleF(44 * s, ty + 38 * s, colW + 160 * s, 24 * s), StringAlignment.Near);

            swW = 172 * s; swH = 88 * s;
            swX = colX + colW / 2 - swW / 2;
            labY = contentBottom - 40 * s - labH;
            swY = labY - 16 * s - swH;
            labW = Math.Max(swW + 110 * s, 250 * s);
            labX = swX + swW / 2 - labW / 2;
            using (var f = Gfx.FontPx(11 * s))
                Gfx.DrawText(g, "点击开关连接 · 自动设置系统代理", f, Theme.Muted,
                    new RectangleF(colX - 20 * s, swY - 34 * s, colW + 40 * s, 22 * s));
        }
        else
        {
            swW = Math.Max(128 * s, Math.Min(190 * s, W * 0.34f));
            swH = swW * 0.52f;
            swX = W - 30 * s - swW;
            labY = contentBottom - 20 * s - labH;
            swY = labY - 14 * s - swH;
            labW = Math.Min(W - 20 * s, swW + 110 * s);
            labX = swX + swW / 2 - labW / 2;
            if (labX < 10 * s) labX = 10 * s;
            if (labX + labW > W - 10 * s) labX = W - 10 * s - labW;
        }
        var swRect = new RectangleF(swX, swY, swW, swH);
        DrawToggle(g, swRect);
        _hitToggle = new RectangleF(swX - 8 * s, swY - 8 * s, swW + 16 * s, swH + 16 * s);

        string exp = BuildExpiryText();
        using (var f = Gfx.FontPx(12.5f * s, FontStyle.Bold))
            Gfx.DrawText(g, exp, f, Theme.Pink, new RectangleF(labX, labY, labW, labH));

        // bottom node selector bar
        _hitBar = new RectangleF(0, H - barH, W, barH);
        var barPathRect = new RectangleF(0, H - barH, W, barH + 28 * s);
        using (var path = Gfx.RoundPath(barPathRect, 24 * s))
        {
            using var b = new SolidBrush(Theme.Dark ? Color.FromArgb(17, 24, 45) : Color.White);
            g.FillPath(b, path);
            if (_hover == "bar")
            {
                using var hb = new SolidBrush(Gfx.A(Theme.Accent, Theme.Dark ? 18 : 26));
                g.FillPath(hb, path);
            }
            using var pen = new Pen(Theme.Border, 1.2f * s);
            g.DrawPath(pen, path);
        }
        // top shadow soft line
        using (var lg = new LinearGradientBrush(new RectangleF(0, H - barH - 16 * s, W, 16 * s),
                   Color.FromArgb(0, 0, 0, 0), Theme.Dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(18, 30, 50, 100), 90f))
        {
            g.FillRectangle(lg, 0, H - barH - 16 * s, W, 16 * s);
        }
        // chevron
        using (var pen = new Pen(Theme.Muted, 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float cx = W / 2f, cy = H - barH + 14 * s;
            g.DrawLines(pen, new[]
            {
                new PointF(cx - 8 * s, cy + 5 * s),
                new PointF(cx, cy),
                new PointF(cx + 8 * s, cy + 5 * s),
            });
        }
        string nodeTitle = _loadingNodes ? "正在加载线路…" : (string.IsNullOrEmpty(_session.NodeName) ? "选择线路" : _session.NodeName);
        using (var f = Gfx.FontPx(16 * s, FontStyle.Bold))
            Gfx.DrawText(g, nodeTitle, f, Theme.Text, new RectangleF(20 * s, H - barH + 25 * s, W - 40 * s, 26 * s));
        using (var f = Gfx.FontPx(11.5f * s))
            Gfx.DrawText(g, _loadingNodes ? "正在同步线路列表" : "独享线路增强网络稳定性+ · 点击切换线路", f, Theme.Muted,
                new RectangleF(20 * s, H - barH + 54 * s, W - 40 * s, 22 * s));
    }

    private void DrawToggle(Graphics g, RectangleF r)
    {
        float s = S;
        float rad = r.Height / 2f;
        Color c1, c2;
        if (_connected) { c1 = Theme.Green; c2 = Theme.Green2; }
        else if (_connecting) { c1 = Theme.Blue; c2 = Theme.Blue2; }
        else { c1 = Theme.Pink; c2 = Theme.Pink2; }

        Gfx.FillRound(g, Theme.Dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(36, 40, 70, 110),
            new RectangleF(r.X, r.Y + 4 * s, r.Width, r.Height), rad);
        using (var path = Gfx.RoundPath(r, rad))
        using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), c1, c2, 25f))
        {
            g.FillPath(b, path);
            using var pen = new Pen(Gfx.A(Color.White, 42), 1.2f * s);
            g.DrawPath(pen, Gfx.RoundPath(new RectangleF(r.X + 1.5f * s, r.Y + 1.5f * s, r.Width - 3 * s, r.Height - 3 * s), rad));
        }
        float kd = r.Height - 10 * s;
        float t = _connecting ? 0.5f : _knobT;
        float kx = r.X + 5 * s + (r.Width - 10 * s - kd) * t;
        float ky = r.Y + 5 * s;
        float kcx = kx + kd / 2f, kcy = ky + kd / 2f;
        Gfx.FillCircle(g, Color.FromArgb(50, 0, 0, 0), kcx, kcy + 2 * s, kd / 2f + 0.5f * s);
        Gfx.FillCircle(g, Color.White, kcx, kcy, kd / 2f);
        if (_connecting)
        {
            using var pen = new Pen(Gfx.A(Theme.Blue, 210), 2.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var ar = new RectangleF(kcx - kd * 0.24f, kcy - kd * 0.24f, kd * 0.48f, kd * 0.48f);
            g.DrawArc(pen, ar, _spinAngle, 110f);
        }
    }

    private string BuildExpiryText()
    {
        if (_session.Level < 2 && _session.Unlimit) return "永久免费";
        if (_session.EndTime <= 0) return "会员信息同步中…";
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long diff = _session.EndTime - now;
        string prefix = _session.Level >= 2 ? "VIP截止" : "免费截止";
        if (diff <= 0) return _session.Level >= 2 ? "VIP已到期" : "免费已到期";
        long d = diff / 86400, h = (diff % 86400) / 3600, m = (diff % 3600) / 60;
        if (d > 0) return $"{prefix}{d}天{h}小时";
        if (h > 0) return $"{prefix}{h}小时{m}分钟";
        return $"{prefix}{m}分钟";
    }

    private enum IconKind { Crown, Refresh, Theme }

    private RectangleF DrawIconButton(Graphics g, RectangleF r, IconKind kind, bool hover)
    {
        float s = S;
        float rad = 12 * s;
        Gfx.FillRound(g, hover ? Theme.Surface2 : Theme.Surface, r, rad);
        Gfx.DrawRound(g, hover ? Theme.Accent : Theme.Border, r, rad, hover ? 1.8f * s : 1.2f * s);
        var c = Theme.Text;
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        using var pen = new Pen(c, 1.9f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (kind == IconKind.Theme)
        {
            if (Theme.Dark)
            {
                // moon
                using var path = new GraphicsPath();
                path.AddArc(cx - 7 * s, cy - 7 * s, 14 * s, 14 * s, 40, 280);
                path.AddArc(cx - 2.5f * s, cy - 8 * s, 14 * s, 14 * s, 130, -110);
                path.CloseFigure();
                using var b = new SolidBrush(Theme.Dark ? Theme.Accent : Theme.Text);
                g.FillPath(b, path);
            }
            else
            {
                Gfx.FillCircle(g, Theme.Accent, cx, cy, 3.4f * s);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4 + Math.PI / 8;
                    float x1 = cx + (float)Math.Cos(a) * 6.2f * s, y1 = cy + (float)Math.Sin(a) * 6.2f * s;
                    float x2 = cx + (float)Math.Cos(a) * 8.4f * s, y2 = cy + (float)Math.Sin(a) * 8.4f * s;
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
            }
        }
        else if (kind == IconKind.Refresh)
        {
            var ar = new RectangleF(cx - 7 * s, cy - 7 * s, 14 * s, 14 * s);
            g.DrawArc(pen, ar, -60, 285);
            float ax = cx + 2.5f * s, ay = cy - 8.2f * s;
            g.DrawLines(pen, new[] { new PointF(ax - 4.2f * s, ay + 0.4f * s), new PointF(ax, ay - 1.5f * s), new PointF(ax + 1.5f * s, ay + 2.4f * s) });
        }
        else
        {
            // crown
            var pts = new[]
            {
                new PointF(cx - 8 * s, cy + 5 * s),
                new PointF(cx - 9 * s, cy - 4 * s),
                new PointF(cx - 4 * s, cy + 0.5f * s),
                new PointF(cx, cy - 7 * s),
                new PointF(cx + 4 * s, cy + 0.5f * s),
                new PointF(cx + 9 * s, cy - 4 * s),
                new PointF(cx + 8 * s, cy + 5 * s),
            };
            g.DrawPolygon(pen, pts);
            g.DrawLine(pen, cx - 7 * s, cy + 5 * s, cx + 7 * s, cy + 5 * s);
        }
        return r;
    }

    private void DrawWindowButtons(Graphics g)
    {
        WindowButtonRects(out var rMin, out var rMax, out var rClose);
        float s = S;
        DrawWinBtn(g, rMin, _hover == "min", false, (cx, cy) => { });
        // min
        if (_hover == "min") Gfx.FillRound(g, Theme.Surface2, rMin, 8 * s);
        using (var pen = new Pen(Theme.Text, 1.7f * s))
        {
            float cx = rMin.X + rMin.Width / 2f, cy = rMin.Y + rMin.Height / 2f;
            g.DrawLine(pen, cx - 5 * s, cy, cx + 5 * s, cy);
            // max
            if (_hover == "max") Gfx.FillRound(g, Theme.Surface2, rMax, 8 * s);
            var mr = new RectangleF(rMax.X + rMax.Width / 2f - 4.6f * s, rMax.Y + rMax.Height / 2f - 4.6f * s, 9.2f * s, 9.2f * s);
            using (var p2 = new Pen(Theme.Text, 1.5f * s)) g.DrawRectangle(p2, mr.X, mr.Y, mr.Width, mr.Height);
            // close
            if (_hover == "close")
            {
                Gfx.FillRound(g, Theme.Pink, rClose, 8 * s);
                using var wp = new Pen(Color.White, 1.8f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                float x = rClose.X + rClose.Width / 2f, y = rClose.Y + rClose.Height / 2f;
                g.DrawLine(wp, x - 5 * s, y - 5 * s, x + 5 * s, y + 5 * s);
                g.DrawLine(wp, x + 5 * s, y - 5 * s, x - 5 * s, y + 5 * s);
            }
            else
            {
                float x = rClose.X + rClose.Width / 2f, y = rClose.Y + rClose.Height / 2f;
                g.DrawLine(pen, x - 5 * s, y - 5 * s, x + 5 * s, y + 5 * s);
                g.DrawLine(pen, x + 5 * s, y - 5 * s, x - 5 * s, y + 5 * s);
            }
        }
    }

    private void DrawWinBtn(Graphics g, RectangleF r, bool hover, bool danger, Action<float, float> _) { }

    private void DrawToast(Graphics g)
    {
        if (string.IsNullOrEmpty(_toast)) { _hitToast = RectangleF.Empty; return; }
        float s = S, W = ClientSize.Width, H = ClientSize.Height;
        var r = new RectangleF(24 * s, H * 0.11f, W - 48 * s, 40 * s);
        _hitToast = r;
        Color bg = _toastError ? Color.FromArgb(238, 244, 63, 94) : Color.FromArgb(238, 24, 170, 110);
        Gfx.FillRound(g, Color.FromArgb(60, 0, 0, 0), new RectangleF(r.X, r.Y + 4 * s, r.Width, r.Height), 12 * s);
        Gfx.FillRound(g, bg, r, 12 * s);
        using var f = Gfx.FontPx(12.5f * s, FontStyle.Bold);
        Gfx.DrawText(g, _toast, f, Color.White, new RectangleF(r.X + 14 * s, r.Y, r.Width - 28 * s, r.Height));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try
        {
            _animTimer.Stop();
            _toastTimer.Stop();
            _pollTimer.Stop();
            _watchTimer.Stop();
            _probing = false;
            _connGen++;
            Theme.Changed -= OnThemeChanged;
            _xray.Dispose();
            SessionStore.SaveSession(_session);
            _api.Dispose();
        }
        catch { }
        base.OnFormClosing(e);
    }
}
