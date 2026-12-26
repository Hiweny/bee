using System.Net;
using System.Net.Http;
using System.Text;
using BeeClient;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("== bee connection test on " + Environment.OSVersion + " ==");

var s = new SessionData
{
    DeviceId = "0123456789abcdef",
    InstallDate = "2026-12-25",
};
using var api = new ApiClient();

try
{
    Console.WriteLine("1) login...");
    await api.LoginAsync(s, "320689", "320689");
    await api.RefreshProfileAsync(s);
    Console.WriteLine($"   login ok: level={s.Level} ({s.LevelName}) unlimit={s.Unlimit} code={s.Code} serverSkew={api.ServerClockSkewSeconds:F1}s");

    var regions = await api.FetchRegionsAsync(s);
    Console.WriteLine($"2) regions={regions.Count}");
    foreach (var r in regions)
        Console.WriteLine($"   [{r.Cid}] {r.Name} :: " + string.Join(", ", r.Nodes.Select(n => $"{n.Id}:{n.Name}:{n.Enable}")));

    // 优先非美国地区节点；美国放最后
    string[] preferred = { "台湾", "香港", "日本", "新加坡", "韩国", "英国", "德国", "加拿大", "澳大利亚", "俄罗斯", "荷兰", "法国" };
    var candidates = new List<(NodeItem node, string region)>();
    foreach (var p in preferred)
        foreach (var r in regions.Where(x => x.Name.Contains(p)))
            foreach (var n in r.Nodes)
                if (n.Enable != 0 && n.Id != 0 && candidates.All(c => c.node.Id != n.Id))
                    candidates.Add((n, r.Name));
    foreach (var r in regions)
        foreach (var n in r.Nodes)
            if (n.Enable != 0 && n.Id != 0 && candidates.All(c => c.node.Id != n.Id))
                candidates.Add((n, r.Name));

    Console.WriteLine($"3) candidates={candidates.Count}, will try up to 10");
    int tried = 0;
    bool success = false;
    foreach (var (item, region) in candidates)
    {
        if (tried >= 10) break;
        tried++;
        Console.WriteLine($"\n--- [{tried}/{Math.Min(10, candidates.Count)}] region={region} node={item.Id} {item.Name}");
        XrayManager xm = null;
        try
        {
            var node = await api.FetchNodeAsync(s, item.Id);
            Console.WriteLine($"    node: {node.Address}:{node.Port} host={node.Host} path={node.Path} net={node.Network} sec={node.Security} aid={node.AlterId}");
            xm = new XrayManager();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await xm.StartAsync(node);
            Console.WriteLine($"    StartAsync OK in {sw.ElapsedMilliseconds}ms (httpPort={xm.HttpPort}, socksPort={xm.SocksPort})");

            string probe = await QueryViaProxyAsync(xm.HttpPort);
            Console.WriteLine("    PROBE: " + probe);
            xm.Stop();
            success = true;
            Console.WriteLine($"\n===== SUCCESS: connected via {region} / {item.Name}, country info: {probe} =====");
            break;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"    FAIL {ex.GetType().Name}: {ex.Message}");
            try { xm?.Stop(); } catch { }
            DumpLog(25);
        }
    }

    if (!success)
    {
        Console.WriteLine("\n===== ALL CANDIDATES FAILED =====");
        DumpLog(60);
    }
    return success ? 0 : 2;
}
catch (Exception ex)
{
    Console.WriteLine("FATAL: " + ex);
    return 3;
}

static async Task<string> QueryViaProxyAsync(int port)
{
    var handler = new SocketsHttpHandler
    {
        Proxy = new WebProxy(new Uri("http://127.0.0.1:" + port)),
        UseProxy = true,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    };
    using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    var sb = new StringBuilder();
    try
    {
        string r1 = await http.GetStringAsync("http://ipinfo.io/json");
        sb.Append("ipinfo=" + r1.Replace("\n", " ").Replace("\r", " "));
    }
    catch (Exception ex) { sb.Append("ipinfo ERR=" + ex.GetType().Name + ":" + ex.Message); }
    try
    {
        string r2 = await http.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace");
        string loc = r2.Split('\n').FirstOrDefault(x => x.StartsWith("loc=")) ?? "";
        string ip = r2.Split('\n').FirstOrDefault(x => x.StartsWith("ip=")) ?? "";
        sb.Append(" | cloudflare=" + ip + " " + loc);
    }
    catch (Exception ex) { sb.Append(" | cloudflare ERR=" + ex.GetType().Name + ":" + ex.Message); }
    try
    {
        using var resp = await http.GetAsync("https://www.google.com/generate_204");
        sb.Append($" | google={(int)resp.StatusCode}");
    }
    catch (Exception ex) { sb.Append(" | google ERR=" + ex.GetType().Name + ":" + ex.Message); }
    return sb.ToString();
}

static void DumpLog(int lines)
{
    try
    {
        string path = Path.Combine(SessionStore.LocalDir, "core.log");
        Console.WriteLine($"    --- core.log (last {lines} lines) ---");
        if (!File.Exists(path)) { Console.WriteLine("    (no core.log)"); return; }
        var all = File.ReadAllLines(path);
        foreach (var l in all.Skip(Math.Max(0, all.Length - lines))) Console.WriteLine("    " + l);
    }
    catch (Exception ex) { Console.WriteLine("    (read log err " + ex.Message + ")"); }
}
