using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeeClient;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("== bee connection matrix test on " + Environment.OSVersion + " ==");

var s = new SessionData { DeviceId = "0123456789abcdef", InstallDate = "2026-12-25" };
using var api = new ApiClient();
try
{
    await api.LoginAsync(s, "320689", "320689");
    await api.RefreshProfileAsync(s);
    Console.WriteLine($"login ok: level={s.Level} ({s.LevelName}) unlimit={s.Unlimit} code={s.Code} skew={api.ServerClockSkewSeconds:F1}s");
    var regions = await api.FetchRegionsAsync(s);
    Console.WriteLine($"regions={regions.Count}");

    // 选一个非美国节点：台湾 52
    NodeItem item = null;
    foreach (var r in regions) foreach (var n in r.Nodes) if (n.Id == 52 && n.Enable != 0) item = n;
    if (item == null) item = regions.SelectMany(r => r.Nodes).First(n => n.Enable != 0 && n.Id != 0);
    Console.WriteLine("test node: " + item.Id + " " + item.Name);

    string coresDir = Environment.GetEnvironmentVariable("BEE_CORES_DIR") ?? AppContext.BaseDirectory;
    string v5 = Path.Combine(coresDir, "core-v5.exe");
    string xray = Path.Combine(coresDir, "core-xray.exe");
    if (!File.Exists(v5)) Console.WriteLine("missing " + v5);
    if (!File.Exists(xray)) Console.WriteLine("missing " + xray);

    var variants = new List<(string name, string core, Func<VmessNode, Dictionary<string, object>> build)>
    {
        ("v5-plain", v5, n => Build(n)),
        ("xray-plain", xray, n => Build(n)),
        ("xray-fp-chrome", xray, n => Build(n, fingerprint: "chrome")),
        ("xray-fp-firefox", xray, n => Build(n, fingerprint: "firefox")),
        ("xray-fp-randomized", xray, n => Build(n, fingerprint: "randomized")),
        ("xray-fp-android", xray, n => Build(n, fingerprint: "android")),
        ("xray-fp-chrome-alpn-h1", xray, n => Build(n, fingerprint: "chrome", alpn: new[] { "http/1.1" })),
        ("xray-host-dns", xray, n => Build(n, useHostAsAddress: true)),
        ("xray-fp-chrome-host-dns", xray, n => Build(n, fingerprint: "chrome", useHostAsAddress: true)),
        ("xray-ua-mozilla", xray, n => Build(n, extraHeaders: new Dictionary<string, string> { ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36", ["Accept-Language"] = "zh-CN,zh;q=0.9" })),
        ("v5-ua-mozilla", v5, n => Build(n, extraHeaders: new Dictionary<string, string> { ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36" })),
        ("v5-aes128gcm", v5, n => Build(n, cipher: "aes-128-gcm")),
        ("v5-level2", v5, n => Build(n, level: 2)),
    };

    bool anyOk = false;
    foreach (var v in variants)
    {
        Console.WriteLine($"\n===== VARIANT {v.name} =====");
        if (!File.Exists(v.core)) { Console.WriteLine("missing core " + v.core); continue; }
        VmessNode node = null;
        try { node = await api.FetchNodeAsync(s, item.Id); }
        catch (Exception ex) { Console.WriteLine("fetch node err " + ex.Message); continue; }
        Console.WriteLine($"node {node.Address}:{node.Port} host={node.Host} path={node.Path} id={node.Uuid} aid={node.AlterId} tls={node.Security} net={node.Network}");
        var cfg = v.build(node);
        var res = await RunCoreAsync(v.core, cfg);
        Console.WriteLine($"RESULT {v.name}: {(res.ok ? "SUCCESS" : "FAIL")} | {res.detail}");
        if (res.ok)
        {
            anyOk = true;
            Console.WriteLine($"***** ${v.name} WORKS! country info: {res.detail} *****");
            break;
        }
    }
    Console.WriteLine("\n===== MATRIX DONE, anyOk=" + anyOk + " =====");
    return anyOk ? 0 : 2;
}
catch (Exception ex)
{
    Console.WriteLine("FATAL " + ex);
    return 3;
}

static Dictionary<string, object> Build(VmessNode node, string fingerprint = null, string[] alpn = null,
    bool useHostAsAddress = false, Dictionary<string, string> extraHeaders = null, string cipher = "auto", int level = 8)
{
    var user = new Dictionary<string, object>
    {
        ["id"] = node.Uuid,
        ["alterId"] = node.AlterId,
        ["security"] = cipher,
        ["level"] = level,
    };
    var vnext = new Dictionary<string, object>
    {
        ["address"] = useHostAsAddress ? node.Host : node.Address,
        ["port"] = node.Port,
        ["users"] = new[] { user },
    };
    var headers = new Dictionary<string, string> { ["Host"] = node.Host ?? "" };
    if (extraHeaders != null) foreach (var kv in extraHeaders) headers[kv.Key] = kv.Value;
    var stream = new Dictionary<string, object>
    {
        ["network"] = "ws",
        ["security"] = "tls",
        ["wsSettings"] = new Dictionary<string, object>
        {
            ["path"] = string.IsNullOrEmpty(node.Path) ? "/" : node.Path,
            ["headers"] = headers,
        },
        ["tlsSettings"] = TlsSettings(node, fingerprint, alpn),
    };
    var proxy = new Dictionary<string, object>
    {
        ["tag"] = "proxy",
        ["protocol"] = "vmess",
        ["settings"] = new Dictionary<string, object> { ["vnext"] = new[] { vnext } },
        ["streamSettings"] = stream,
        ["mux"] = new Dictionary<string, object> { ["enabled"] = false },
    };
    return new Dictionary<string, object>
    {
        ["log"] = new Dictionary<string, object> { ["loglevel"] = "info" },
        ["inbounds"] = new object[]
        {
            new Dictionary<string, object> { ["tag"] = "socks", ["listen"] = "127.0.0.1", ["port"] = 18108, ["protocol"] = "socks", ["settings"] = new Dictionary<string, object> { ["auth"] = "noauth", ["udp"] = true } },
            new Dictionary<string, object> { ["tag"] = "http", ["listen"] = "127.0.0.1", ["port"] = 18109, ["protocol"] = "http", ["settings"] = new Dictionary<string, object>() },
        },
        ["outbounds"] = new object[]
        {
            proxy,
            new Dictionary<string, object> { ["tag"] = "direct", ["protocol"] = "freedom", ["settings"] = new Dictionary<string, object>() },
        },
        ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
    };
}

static Dictionary<string, object> TlsSettings(VmessNode node, string fingerprint, string[] alpn)
{
    var t = new Dictionary<string, object>
    {
        ["allowInsecure"] = true,
        ["serverName"] = node.Host ?? node.Address,
    };
    if (!string.IsNullOrEmpty(fingerprint)) t["fingerprint"] = fingerprint;
    if (alpn != null) t["alpn"] = alpn;
    return t;
}

static async Task<(bool ok, string detail)> RunCoreAsync(string core, Dictionary<string, object> cfg)
{
    string dir = Path.Combine(Path.GetTempPath(), "bee-matrix-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    string cfgPath = Path.Combine(dir, "config.json");
    await File.WriteAllTextAsync(cfgPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
    var psi = new ProcessStartInfo { FileName = core, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
    psi.ArgumentList.Add("run"); psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(cfgPath);
    var proc = new Process { StartInfo = psi };
    var log = new StringBuilder();
    proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    try
    {
        proc.Start();
        proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
        bool up = false;
        for (int i = 0; i < 50 && !proc.HasExited; i++)
        {
            try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, 18109); up = true; break; } catch { await Task.Delay(100); }
        }
        if (!up || proc.HasExited)
        {
            await Task.Delay(500);
            return (false, "core not listening; " + Tail(log.ToString(), 8));
        }
        var handler = new SocketsHttpHandler
        {
            Proxy = new WebProxy(new Uri("http://127.0.0.1:18109")),
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            AllowAutoRedirect = false,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        string detail = "";
        bool ok = false;
        try
        {
            using var resp = await http.GetAsync("http://www.gstatic.com/generate_204");
            ok = (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 400;
            detail = "gstatic=" + (int)resp.StatusCode;
        }
        catch (Exception ex) { detail = "gstatic ERR " + ex.GetType().Name + ": " + ex.Message; }
        if (ok)
        {
            try
            {
                string ip = await http.GetStringAsync("http://ipinfo.io/json");
                detail += " | ipinfo=" + ip.Replace("\n", " ").Replace("\r", " ");
            }
            catch (Exception ex) { detail += " | ipinfo ERR " + ex.Message; }
        }
        else
        {
            detail += " | " + Tail(log.ToString(), 12);
        }
        return (ok, detail);
    }
    finally
    {
        try { if (!proc.HasExited) proc.Kill(true); } catch { }
        try { proc.WaitForExit(1000); } catch { }
        try { proc.Dispose(); } catch { }
        try { Directory.Delete(dir, true); } catch { }
    }
}

static string Tail(string text, int n)
{
    var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    return string.Join(" || ", lines.Skip(Math.Max(0, lines.Length - n)).Select(x => x.Trim()));
}
