using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace BeeClient;

public sealed class XrayManager : IDisposable
{
    private const string InetKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private Process _proc;
    private string _xrayPath;
    private string _configPath;
    private readonly List<string> _recentLog = new();

    public int SocksPort { get; private set; }
    public int HttpPort { get; private set; }
    public bool IsRunning => _proc != null && !_proc.HasExited;
    public event Action<string> StateChanged;

    public XrayManager()
    {
        _configPath = Path.Combine(SessionStore.LocalDir, "config.json");
        _xrayPath = Path.Combine(SessionStore.LocalDir, "xray.exe");
    }

    private void EnsureXray()
    {
        try
        {
            if (File.Exists(_xrayPath) && new FileInfo(_xrayPath).Length > 2_000_000) return;
            var asm = Assembly.GetExecutingAssembly();
            using var s = asm.GetManifestResourceStream("BeeClient.xray.exe");
            if (s == null)
                throw new ApiException("程序未内置代理核心，请重新下载完整安装包");
            string tmp = _xrayPath + ".tmp";
            using (var f = File.Create(tmp))
            {
                s.CopyTo(f);
            }
            if (File.Exists(_xrayPath)) File.Delete(_xrayPath);
            File.Move(tmp, _xrayPath);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            throw new ApiException("释放代理核心失败：" + ex.Message);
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
            if (_recentLog.Count > 20) _recentLog.RemoveAt(0);
        }
    }

    private string LogTail()
    {
        lock (_recentLog)
        {
            return string.Join(" | ", _recentLog.GetRange(Math.Max(0, _recentLog.Count - 3), Math.Min(3, _recentLog.Count)));
        }
    }

    public async Task StartAsync(VmessNode node)
    {
        StopProcessOnly();
        EnsureXray();
        SocksPort = FreePort();
        HttpPort = FreePort();
        while (HttpPort == SocksPort) HttpPort = FreePort();
        lock (_recentLog) _recentLog.Clear();

        var cfg = BuildConfig(node, SocksPort, HttpPort);
        string json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_configPath, json).ConfigureAwait(false);

        var psi = new ProcessStartInfo
        {
            FileName = _xrayPath,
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
            if (!_disposingProc)
            {
                try { StateChanged?.Invoke("exited"); } catch { }
            }
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        _proc = proc;

        // wait until the local proxy ports accept connections (or process dies)
        var sw = Stopwatch.StartNew();
        bool ready = false;
        while (sw.ElapsedMilliseconds < 3500)
        {
            if (proc.HasExited) break;
            try
            {
                using var c = new TcpClient();
                var task = c.ConnectAsync(IPAddress.Loopback, SocksPort);
                if (await Task.WhenAny(task, Task.Delay(180)).ConfigureAwait(false) == task && c.Connected)
                {
                    ready = true;
                    break;
                }
            }
            catch { }
            await Task.Delay(120).ConfigureAwait(false);
        }
        if (!ready || proc.HasExited)
        {
            string tail = LogTail();
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            _proc = null;
            throw new ApiException("代理核心启动失败" + (string.IsNullOrEmpty(tail) ? "" : "：" + tail));
        }

        SetSystemProxy(HttpPort);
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
        var stream = new Dictionary<string, object>
        {
            ["network"] = string.IsNullOrEmpty(node.Network) ? "ws" : node.Network,
            ["security"] = string.IsNullOrEmpty(node.Security) ? "tls" : node.Security,
        };
        if (string.Equals(node.Network, "tcp", StringComparison.OrdinalIgnoreCase))
        {
            stream["network"] = "tcp";
        }
        else
        {
            stream["wsSettings"] = new Dictionary<string, object>
            {
                ["path"] = string.IsNullOrEmpty(node.Path) ? "/" : node.Path,
                ["headers"] = new Dictionary<string, string> { ["Host"] = node.Host ?? "" },
                ["connectionReuse"] = true,
            };
        }
        if (string.Equals(node.Security, "tls", StringComparison.OrdinalIgnoreCase))
        {
            stream["tlsSettings"] = new Dictionary<string, object>
            {
                ["allowInsecure"] = true,
                ["serverName"] = node.Host ?? "",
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
            ["log"] = new Dictionary<string, object> { ["loglevel"] = "warning" },
            ["inbounds"] = inbounds,
            ["outbounds"] = outbounds,
            ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
        };
        return cfg;
    }

    private bool _disposingProc;

    private void StopProcessOnly()
    {
        var p = _proc;
        _proc = null;
        if (p == null) return;
        _disposingProc = true;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(true);
                p.WaitForExit(1500);
            }
        }
        catch { }
        finally
        {
            _disposingProc = false;
            try { p.Dispose(); } catch { }
        }
    }

    public void Stop()
    {
        StopProcessOnly();
        RestoreSystemProxy();
        try { StateChanged?.Invoke("stopped"); } catch { }
    }

    public void Dispose()
    {
        Stop();
    }

    /* ------------------------------------------------------------------ */
    /* windows system proxy                                                */
    /* ------------------------------------------------------------------ */

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private static void NotifyProxyChanged()
    {
        try
        {
            InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // SETTINGS_CHANGED
            InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // REFRESH
        }
        catch { }
    }

    private void SetSystemProxy(int port)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(InetKey, true);
            if (key == null) return;
            if (!File.Exists(SessionStore.ProxyBackupPath))
            {
                var backup = new ProxyBackup
                {
                    Enable = key.GetValue("ProxyEnable")?.ToString(),
                    Server = key.GetValue("ProxyServer")?.ToString(),
                    Override = key.GetValue("ProxyOverride")?.ToString(),
                };
                File.WriteAllText(SessionStore.ProxyBackupPath, JsonSerializer.Serialize(backup));
            }
            key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            key.SetValue("ProxyServer", "127.0.0.1:" + port, RegistryValueKind.String);
            key.SetValue("ProxyOverride", "localhost;127.0.0.1;<local>", RegistryValueKind.String);
            NotifyProxyChanged();
        }
        catch { }
    }

    public static void RestoreSystemProxy()
    {
        try
        {
            if (!File.Exists(SessionStore.ProxyBackupPath)) return;
            var backup = JsonSerializer.Deserialize<ProxyBackup>(File.ReadAllText(SessionStore.ProxyBackupPath));
            using var key = Registry.CurrentUser.OpenSubKey(InetKey, true);
            if (key != null && backup != null)
            {
                if (string.IsNullOrEmpty(backup.Enable))
                    key.DeleteValue("ProxyEnable", false);
                else
                    key.SetValue("ProxyEnable", backup.Enable == "1" ? 1 : 0, RegistryValueKind.DWord);
                if (backup.Server == null) key.DeleteValue("ProxyServer", false);
                else key.SetValue("ProxyServer", backup.Server, RegistryValueKind.String);
                if (backup.Override == null) key.DeleteValue("ProxyOverride", false);
                else key.SetValue("ProxyOverride", backup.Override, RegistryValueKind.String);
                NotifyProxyChanged();
            }
            File.Delete(SessionStore.ProxyBackupPath);
        }
        catch { }
    }
}
