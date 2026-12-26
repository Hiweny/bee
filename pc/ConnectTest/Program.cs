using System.Net.Http;
using System.Text;
Console.OutputEncoding = Encoding.UTF8;
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
var ips = new List<string>();
for (int i = 0; i < 12; i++)
{
    try { ips.Add((await http.GetStringAsync("https://api.ipify.org")).Trim()); }
    catch (Exception ex) { ips.Add("ERR:" + ex.Message); }
}
Console.WriteLine("egress IPs (12 calls): " + string.Join(", ", ips));
Console.WriteLine("distinct: " + ips.Distinct().Count());
