using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace BeeClient;

public sealed class CoreStartException : ApiException
{
    public CoreStartException(string message) : base(message) { }
}

public sealed class NodeUnreachableException : ApiException
{
    public NodeUnreachableException(string message) : base(message) { }
}

/// <summary>
/// 管理内置 Xray 核心与 Windows 系统代理。
/// 关键安全原则：
/// 1. 只有在本机代理端口真正能通过节点访问外网时，才写入系统代理；
/// 2. 核心意外退出、连接探测失败、程序退出/异常时，第一时间恢复系统代理，绝不留下断网状态。
/// </summary>
public sealed class XrayManager : IDisposable
{
    private const string InetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private static readonly string[] ProbeUrls =
    {
        "http://www.gstatic.com/generate_204",
        "https://www.gstatic.com/generate_204",
        "http://www.baidu.com/",
        "https://www.baidu.com/",
    };

    private Process _proc;
    private readonly string _corePath;
    private readonly string _configPath;
    private readonly string _logPath;
    private readonly List<string> _recentLog = new();
    private volatile bool _disposed;

    public int SocksPort { get; private set; }
    public int HttpPort { get; private set; }
    public bool IsRunning => !_disposed && _proc != null && !_proc.HasExited;
    public event Action<string> StateChanged;

    public XrayManager()
    {
        _configPath = Path.Combine(SessionStore.LocalDir, "core-config.json");
        _corePath = Path.Combine(SessionStore.LocalDir, "bee-core.exe");
        _logPath = Path.Combine(SessionStore.LocalDir, "core.log");
    }

    private void EnsureCore()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var s = asm.GetManifestResourceStream("BeeClient.core.bin");
            if (s == null)
                throw new CoreStartException("程序未内置代理核心，请重新下载完整安装包");
            long expected = s.CanSeek ? s.Length : 0;
            if (File.Exists(_corePath))
            {
                long len = new FileInfo(_corePath).Length;
                // 大小一致才复用，避免复用上次被杀毒软件破坏/写了一半的文件
                if ((expected > 0 && len == expected) || (expected == 0 && len > 20_000_000)) return;
            }
            string tmp = _corePath + ".tmp";
            using (var f = File.Create(tmp)) s.CopyTo(f);
            if (File.Exists(_corePath)) File.Delete(_corePath);
            File.Move(tmp, _corePath);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            throw new CoreStartException("释放代理核心失败（可能被杀毒软件拦截，请将 bee 加入信任）：" + ex.Message);
        }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private void AppendLog(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (_recentLog)
        {
            _recentLog.Add(line);
            if (_recentLog.Count > 40) _recentLog.RemoveAt(0);
            try { File.AppendAllText(_logPath, line + Environment.NewLine); } catch { }
        }
    }

    private string LogTail()
    {
        lock (_recentLog)
        {
            int take = Math.Min(4, _recentLog.Count);
            return take <= 0 ? "" : string.Join(" | ", _recentLog.GetRange(_recentLog.Count - take, take));
        }
    }

    private static void KillProcess(Process p)
    {
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(true);
                p.WaitForExit(1500);
            }
        }
        catch { }
        try { p.Dispose(); } catch { }
    }

    private void StopProcessOnly()
    {
        var p = Interlocked.Exchange(ref _proc, null);
        KillProcess(p);
    }

    private static async Task<bool> PortOpenAsync(int port, int timeoutMs)
    {
        try
        {
            using var c = new TcpClient();
            var task = c.ConnectAsync(IPAddress.Loopback, port);
            var done = await Task.WhenAny(task, Task.Delay(timeoutMs)).ConfigureAwait(false);
            return done == task && task.IsCompletedSuccessfully && c.Connected;
        }
        catch { return false; }
    }

    public async Task StartAsync(VmessNode node)
    {
        if (_disposed) throw new ApiException("客户端正在退出");
        StopProcessOnly();
        EnsureCore();
        // 先清掉任何历史遗留的失效代理，确保以“原始网络状态”作为备份基线
        try { RestoreSystemProxy(); } catch { }
        SocksPort = FreePort();
        HttpPort = FreePort();
        while (HttpPort == SocksPort) HttpPort = FreePort();
        lock (_recentLog) _recentLog.Clear();
        try { File.WriteAllText(_logPath, ""); } catch { }

        var cfg = BuildConfig(node, SocksPort, HttpPort);
        string json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_configPath, json).ConfigureAwait(false);

        var psi = new ProcessStartInfo
        {
            FileName = _corePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = SessionStore.LocalDir,
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(_configPath);

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => AppendLog(e.Data);
        proc.ErrorDataReceived += (_, e) => AppendLog(e.Data);
        proc.Exited += (_, _) =>
        {
            // 主动停止时 _proc 已被置空，这里只处理意外退出
            if (!ReferenceEquals(_proc, proc)) return;
            _proc = null;
            // 核心没了就必须立刻还原本机网络，避免系统代理指向死端口导致整机断网
            try { RestoreSystemProxy(); } catch { }
            try { StateChanged?.Invoke("exited"); } catch { }
        };

        _proc = proc;
        try
        {
            proc.Start();
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_proc, proc)) _proc = null;
            try { proc.Dispose(); } catch { }
            throw new CoreStartException("无法启动代理核心（可能被安全软件拦截，请将 bee 加入信任列表）：" + ex.Message);
        }
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        // 等两个本地端口都可连接，说明核心已完整启动（首次运行可能被杀毒软件扫描，给足 20 秒）
        var sw = Stopwatch.StartNew();
        bool ready = false;
        while (sw.ElapsedMilliseconds < 20_000)
        {
            if (proc.HasExited) break;
            if (await PortOpenAsync(SocksPort, 200).ConfigureAwait(false) &&
                await PortOpenAsync(HttpPort, 200).ConfigureAwait(false))
            {
                ready = true;
                break;
            }
            await Task.Delay(120).ConfigureAwait(false);
        }

        if (_disposed || !ReferenceEquals(_proc, proc))
        {
            if (ReferenceEquals(_proc, proc)) _proc = null;
            KillProcess(proc);
            throw new ApiException("连接已取消");
        }

        if (!ready || proc.HasExited)
        {
            string tail = LogTail();
            if (ReferenceEquals(_proc, proc)) _proc = null;
            KillProcess(proc);
            throw new CoreStartException("代理核心启动失败" + (string.IsNullOrEmpty(tail) ? "" : "：" + tail));
        }

        // 关键步骤：先实测节点是否真的能上网，通了才动系统代理（首次握手可能较慢，给足 18 秒）
        bool tunnelOk = await VerifyProxyAsync(HttpPort, 18_000).ConfigureAwait(false);

        if (_disposed || !ReferenceEquals(_proc, proc))
        {
            if (ReferenceEquals(_proc, proc)) _proc = null;
            KillProcess(proc);
            try { RestoreSystemProxy(); } catch { }
            throw new ApiException("连接已取消");
        }

        if (!tunnelOk)
        {
            if (ReferenceEquals(_proc, proc)) _proc = null;
            KillProcess(proc);
            try { RestoreSystemProxy(); } catch { }
            throw new NodeUnreachableException("当前节点无法连通（节点无响应或握手超时），已保持系统网络设置不变");
        }

        if (!SetSystemProxy(HttpPort))
        {
            if (ReferenceEquals(_proc, proc)) _proc = null;
            KillProcess(proc);
            try { RestoreSystemProxy(); } catch { }
            throw new CoreStartException("无法写入系统代理设置，请检查权限后重试");
        }
    }

    /// <summary>通过本地代理端口实际访问探测地址，验证节点是否可用。</summary>
    public async Task<bool> ProbeAsync(int timeoutMs = 15_000)
    {
        int port = HttpPort;
        var p = _proc;
        if (_disposed || p == null || p.HasExited || port <= 0) return false;
        bool ok = await VerifyProxyAsync(port, timeoutMs).ConfigureAwait(false);
        return ok && !_disposed && IsRunning;
    }

    private static async Task<bool> VerifyProxyAsync(int httpPort, int timeoutMs)
    {
        using var cts = new CancellationTokenSource(timeoutMs);
        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy(new Uri("http://127.0.0.1:" + httpPort)),
            UseProxy = true,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(Math.Min(timeoutMs, 8000)),
            PooledConnectionLifetime = TimeSpan.FromSeconds(20),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        var tasks = new List<Task<bool>>();
        foreach (var url in ProbeUrls) tasks.Add(ProbeOneAsync(http, url, cts.Token));
        while (tasks.Count > 0)
        {
            var done = await Task.WhenAny(tasks).ConfigureAwait(false);
            tasks.Remove(done);
            bool ok = false;
            try { ok = await done.ConfigureAwait(false); } catch { }
            if (ok)
            {
                try { cts.Cancel(); } catch { }
                return true;
            }
        }
        return false;
    }

    private static async Task<bool> ProbeOneAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            // 核心在节点不通时可能返回 502/503/504，不能当作可用；2xx/3xx 才说明远端确实响应了
            int code = (int)resp.StatusCode;
            return code >= 200 && code < 400;
        }
        catch { return false; }
    }

    private static Dictionary<string, object> BuildConfig(VmessNode node, int socksPort, int httpPort)
    {
        var user = new Dictionary<string, object>
        {
            ["id"] = node.Uuid,
            ["alterId"] = node.AlterId,
            ["security"] = "auto",
            ["level"] = 8,
        };
        var vnext = new Dictionary<string, object>
        {
            ["address"] = node.Address,
            ["port"] = node.Port,
            ["users"] = new[] { user },
        };
        bool useTls = string.Equals(node.Security, "tls", StringComparison.OrdinalIgnoreCase);
        string network = string.IsNullOrWhiteSpace(node.Network) ? "ws" : node.Network.Trim().ToLowerInvariant();
        string host = node.Host ?? "";
        string sni = !string.IsNullOrWhiteSpace(node.Sni) ? node.Sni
            : (!string.IsNullOrWhiteSpace(host) ? host : node.Address);

        var stream = new Dictionary<string, object>
        {
            ["network"] = network,
            ["security"] = useTls ? "tls" : "none",
        };
        if (network == "ws")
        {
            stream["wsSettings"] = new Dictionary<string, object>
            {
                ["path"] = string.IsNullOrEmpty(node.Path) ? "/" : node.Path,
                ["headers"] = new Dictionary<string, string> { ["Host"] = host },
                ["connectionReuse"] = true,
            };
        }
        if (useTls)
        {
            stream["tlsSettings"] = new Dictionary<string, object>
            {
                ["allowInsecure"] = true,
                ["serverName"] = sni,
            };
        }
        var proxy = new Dictionary<string, object>
        {
            ["tag"] = "proxy",
            ["protocol"] = "vmess",
            ["settings"] = new Dictionary<string, object> { ["vnext"] = new[] { vnext } },
            ["streamSettings"] = stream,
            ["mux"] = new Dictionary<string, object> { ["enabled"] = false },
        };
        var inbounds = new object[]
        {
            new Dictionary<string, object>
            {
                ["tag"] = "socks",
                ["listen"] = "127.0.0.1",
                ["port"] = socksPort,
                ["protocol"] = "socks",
                ["settings"] = new Dictionary<string, object> { ["auth"] = "noauth", ["udp"] = true },
            },
            new Dictionary<string, object>
            {
                ["tag"] = "http",
                ["listen"] = "127.0.0.1",
                ["port"] = httpPort,
                ["protocol"] = "http",
                ["settings"] = new Dictionary<string, object>(),
            },
        };
        var outbounds = new object[]
        {
            proxy,
            new Dictionary<string, object> { ["tag"] = "direct", ["protocol"] = "freedom", ["settings"] = new Dictionary<string, object>() },
        };
        var cfg = new Dictionary<string, object>
        {
            ["log"] = new Dictionary<string, object>
            {
                ["loglevel"] = Environment.GetEnvironmentVariable("BEE_LOG_LEVEL") is { Length: > 0 } lv ? lv : "warning"
            },
            ["inbounds"] = inbounds,
            ["outbounds"] = outbounds,
            ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
        };
        return cfg;
    }

    public void Stop()
    {
        StopProcessOnly();
        try { RestoreSystemProxy(); } catch { }
        try { StateChanged?.Invoke("stopped"); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    /* ------------------------------------------------------------------ */
    /* windows system proxy                                                */
    /* ------------------------------------------------------------------ */

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, IntPtr dwBufferLength);

    private static void NotifyProxyChanged()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, IntPtr.Zero); // SETTINGS_CHANGED
            InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, IntPtr.Zero); // REFRESH
        }
        catch { }
    }

    private bool SetSystemProxy(int port)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InetKey, true) ?? Registry.CurrentUser.CreateSubKey(InetKey, true);
            if (key == null) return false;
            if (!File.Exists(SessionStore.ProxyBackupPath))
            {
                var backup = new ProxyBackup
                {
                    Enable = key.GetValue("ProxyEnable")?.ToString(),
                    Server = key.GetValue("ProxyServer")?.ToString(),
                    Override = key.GetValue("ProxyOverride")?.ToString(),
                };
                File.WriteAllText(SessionStore.ProxyBackupPath, JsonSerializer.Serialize(backup));
                if (!File.Exists(SessionStore.ProxyBackupPath)) return false;
            }
            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            key.SetValue("ProxyServer", "127.0.0.1:" + port, RegistryValueKind.String);
            key.SetValue("ProxyOverride", "localhost;127.0.0.1;<local>", RegistryValueKind.String);
            NotifyProxyChanged();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>恢复连接前的系统代理；若没有备份但检测到历史遗留的失效 127.0.0.1 代理，也会将其关闭。</summary>
    public static void RestoreSystemProxy()
    {
        try
        {
            if (!File.Exists(SessionStore.ProxyBackupPath))
            {
                ClearDeadLoopbackProxyIfAny();
                return;
            }
            var backup = JsonSerializer.Deserialize<ProxyBackup>(File.ReadAllText(SessionStore.ProxyBackupPath));
            using var key = Registry.CurrentUser.OpenSubKey(InetKey, true);
            if (backup == null || key == null) return; // 没恢复成功就保留备份，下次启动再试
            if (string.IsNullOrEmpty(backup.Enable))
                key.DeleteValue("ProxyEnable", false);
            else
                key.SetValue("ProxyEnable", backup.Enable == "1" ? 1 : 0, RegistryValueKind.DWord);
            if (backup.Server == null) key.DeleteValue("ProxyServer", false);
            else key.SetValue("ProxyServer", backup.Server, RegistryValueKind.String);
            if (backup.Override == null) key.DeleteValue("ProxyOverride", false);
            else key.SetValue("ProxyOverride", backup.Override, RegistryValueKind.String);
            NotifyProxyChanged();
            try { File.Delete(SessionStore.ProxyBackupPath); } catch { }
        }
        catch { }
    }

    private static bool PortAccepts(int port)
    {
        try
        {
            using var c = new TcpClient();
            var task = c.ConnectAsync(IPAddress.Loopback, port);
            return task.Wait(160) && c.Connected;
        }
        catch { return false; }
    }

    /// <summary>
    /// 若系统代理被指向一个已经没有人监听的本地回环端口（例如旧版本异常退出遗留），将其关闭，恢复上网。
    /// 如果该端口仍有程序在监听（如其他代理软件），则不做任何修改。
    /// </summary>
    public static void ClearDeadLoopbackProxyIfAny()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InetKey, true);
            if (key == null) return;
            if (Convert.ToInt32(key.GetValue("ProxyEnable") ?? 0) != 1) return;
            string server = key.GetValue("ProxyServer") as string;
            if (string.IsNullOrWhiteSpace(server)) return;

            var ports = new List<int>();
            foreach (var raw in server.Split(';'))
            {
                string v = raw.Trim();
                if (v.Length == 0) continue;
                int eq = v.IndexOf('=');
                if (eq >= 0) v = v.Substring(eq + 1).Trim();
                if (v.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) v = v.Substring(7);
                else if (v.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) v = v.Substring(8);
                else if (v.StartsWith("socks://", StringComparison.OrdinalIgnoreCase) ||
                         v.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) v = v.Substring(v.IndexOf("://", StringComparison.Ordinal) + 3);
                int slash = v.IndexOf('/');
                if (slash >= 0) v = v.Substring(0, slash);
                int idx = v.LastIndexOf(':');
                if (idx <= 0) return;
                string host = v.Substring(0, idx).Trim('[', ']');
                bool loopback = host == "127.0.0.1" || host == "::1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
                if (!loopback) return;
                if (!int.TryParse(v.Substring(idx + 1), out int port) || port <= 0 || port > 65535) return;
                ports.Add(port);
            }
            if (ports.Count == 0) return;
            foreach (int p in ports)
            {
                if (PortAccepts(p)) return; // 本地代理仍在运行，尊重它
            }
            key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
            NotifyProxyChanged();
        }
        catch { }
    }
}
