using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeeClient;

Console.OutputEncoding = Encoding.UTF8;
using var ipHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
try { Console.WriteLine("EGRESS: " + (await ipHttp.GetStringAsync("https://ipinfo.io/json")).Replace("\n", " ")); } catch (Exception ex) { Console.WriteLine("egress err " + ex.Message); }

string core = Environment.GetEnvironmentVariable("BEE_CORE") ?? "v2ray";
var s = new SessionData { DeviceId = "0123456789abcdef", InstallDate = "2026-12-25" };
using var api = new ApiClient();
try
{
    await api.LoginAsync(s, "320689", "320689");
    try { await api.RefreshProfileAsync(s); } catch { }
    var regions = await api.FetchRegionsAsync(s);
    var item = regions.SelectMany(r => r.Nodes).FirstOrDefault(n => n.Id == 9 && n.Enable != 0)
               ?? regions.SelectMany(r => r.Nodes).First(n => n.Enable != 0 && n.Id != 0);
    var n = await api.FetchNodeAsync(s, item.Id);
    Console.WriteLine($"node {item.Id} {item.Name}: {n.Address}:{n.Port} host={n.Host} path={n.Path} id={n.Uuid} aid={n.AlterId} net={n.Network} sec={n.Security}");
    string addr = n.Address; int port = n.Port; string host = n.Host; string path = n.Path; string uuid = n.Uuid; int aid = n.AlterId;

    int lport = 23109;
    var cfg = new Dictionary<string, object>
    {
        ["log"] = new Dictionary<string, object> { ["loglevel"] = "info" },
        ["inbounds"] = new object[]
        {
            new Dictionary<string, object> { ["tag"] = "socks", ["listen"] = "127.0.0.1", ["port"] = lport - 1, ["protocol"] = "socks", ["settings"] = new Dictionary<string, object> { ["auth"] = "noauth", ["udp"] = true } },
            new Dictionary<string, object> { ["tag"] = "http", ["listen"] = "127.0.0.1", ["port"] = lport, ["protocol"] = "http", ["settings"] = new Dictionary<string, object>() },
        },
        ["outbounds"] = new object[]
        {
            new Dictionary<string, object>
            {
                ["tag"] = "proxy", ["protocol"] = "vmess",
                ["settings"] = new Dictionary<string, object>
                {
                    ["vnext"] = new[] { new Dictionary<string, object> { ["address"] = addr, ["port"] = port, ["users"] = new[] { new Dictionary<string, object> { ["id"] = uuid, ["alterId"] = aid, ["security"] = "auto", ["level"] = 8 } } } },
                },
                ["streamSettings"] = new Dictionary<string, object>
                {
                    ["network"] = "ws", ["security"] = "tls",
                    ["wsSettings"] = new Dictionary<string, object> { ["path"] = string.IsNullOrEmpty(path) ? "/" : path, ["headers"] = new Dictionary<string, string> { ["Host"] = host ?? "" } },
                    ["tlsSettings"] = new Dictionary<string, object> { ["allowInsecure"] = true, ["serverName"] = string.IsNullOrEmpty(host) ? addr : host },
                },
                ["mux"] = new Dictionary<string, object> { ["enabled"] = false },
            },
            new Dictionary<string, object> { ["tag"] = "direct", ["protocol"] = "freedom", ["settings"] = new Dictionary<string, object>() },
        },
        ["routing"] = new Dictionary<string, object> { ["domainStrategy"] = "AsIs", ["rules"] = Array.Empty<object>() },
    };
    string dir = Path.Combine(Path.GetTempPath(), "bee-vantage-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    string cfgPath = Path.Combine(dir, "config.json");
    await File.WriteAllTextAsync(cfgPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
    var psi = new ProcessStartInfo { FileName = core, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(core) ?? "." };
    psi.ArgumentList.Add("run"); psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(cfgPath);
    var proc = new Process { StartInfo = psi };
    var log = new StringBuilder();
    proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
    proc.Start(); proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
    bool up = false;
    for (int i = 0; i < 80 && !proc.HasExited; i++)
    {
        try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, lport); up = true; break; } catch { await Task.Delay(100); }
    }
    Console.WriteLine("core up=" + up + " exited=" + proc.HasExited);
    if (up)
    {
        var handler = new SocketsHttpHandler { Proxy = new WebProxy("http://127.0.0.1:" + lport), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(8), AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        foreach (var url in new[] { "http://www.gstatic.com/generate_204", "http://www.baidu.com/" })
        {
            try { using var r = await http.GetAsync(url); Console.WriteLine($"PROBE {url} => {(int)r.StatusCode}"); if ((int)r.StatusCode < 400) { try { Console.WriteLine("IPINFO: " + (await http.GetStringAsync("http://ipinfo.io/json")).Replace("\n", " ")); } catch { } } }
            catch (Exception ex) { Console.WriteLine($"PROBE {url} ERR {ex.GetType().Name}: {ex.Message}"); }
        }
        try
        {
            var h2 = new SocketsHttpHandler { Proxy = new WebProxy("http://127.0.0.1:" + lport), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(8) };
            using var http2 = new HttpClient(h2) { Timeout = TimeSpan.FromSeconds(12) };
            var body = await http2.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace");
            Console.WriteLine("CF: " + string.Join(" | ", body.Split('\n').Where(x => x.StartsWith("ip=") || x.StartsWith("loc="))));
        }
        catch (Exception ex) { Console.WriteLine("CF ERR " + ex.GetType().Name + ": " + ex.Message); }
    }
    try { if (!proc.HasExited) proc.Kill(true); } catch { }
    proc.WaitForExit(1000);
    Console.WriteLine("LOG:\n" + string.Join("\n", log.ToString().Split('\n').TakeLast(8)));
    try { Directory.Delete(dir, true); } catch { }
}
catch (Exception ex) { Console.WriteLine("FATAL " + ex); }
