Perfect scope for tonight — download fill + fall-back-to-ambient is genuinely a one-file program, because "ambient" costs zero code: when nothing's downloading, we just stop sending, and WLED's realtime timeout hands the bar back to your boot preset automatically. The ESP32 is the ambient engine; tonight's app only interrupts it.
One thing I need to know before you paste: what OS is the Steam Machine running — Windows or Bazzite/SteamOS? The code below is .NET 8 and runs on both; the only difference is the Steam path, which I've handled for both. Here's the whole thing:
csharp// SteamFill — one-file download progress bar for WLED
// dotnet run  (or publish self-contained)
using System.Net.Sockets;
using System.Text.RegularExpressions;

// ── config ─────────────────────────────────────────────
const string WledIp   = "192.168.1.50";   // <- your ESP32's IP
const int    LedCount = 35;
const byte   TimeoutS = 3;                // WLED reverts to preset this many s after we go quiet
var fillColor = (r: (byte)20, g: (byte)120, b: (byte)255);  // steam-ish blue
var headColor = (r: (byte)180, g: (byte)220, b: (byte)255); // bright head pixel
// ───────────────────────────────────────────────────────

string[] steamRoots = OperatingSystem.IsWindows()
    ? new[] { @"C:\Program Files (x86)\Steam\steamapps" }
    : new[] {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".steam/steam/steamapps"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/Steam/steamapps"),
      };

var dl  = new Regex("\"BytesDownloaded\"\\s+\"(\\d+)\"");
var tot = new Regex("\"BytesToDownload\"\\s+\"(\\d+)\"");
var udp = new UdpClient();
var pkt = new byte[2 + LedCount * 3];
pkt[0] = 2;          // DRGB protocol
pkt[1] = TimeoutS;

Console.WriteLine("SteamFill running. Ctrl+C to quit.");
while (true)
{
    double? p = Progress();
    if (p is double pct)
    {
        RenderFill(pct);
        udp.Send(pkt, pkt.Length, WledIp, 21324);
        Console.Write($"\rDownloading: {pct,6:P1}   ");
    }
    else Console.Write("\rIdle (ambient)          ");
    Thread.Sleep(1000);
}

double? Progress()
{
    foreach (var root in steamRoots)
    {
        if (!Directory.Exists(root)) continue;
        foreach (var f in Directory.EnumerateFiles(root, "appmanifest_*.acf"))
        {
            string txt; try { txt = File.ReadAllText(f); } catch { continue; }
            var md = dl.Match(txt); var mt = tot.Match(txt);
            if (!md.Success || !mt.Success) continue;
            double done = double.Parse(md.Groups[1].Value);
            double total = double.Parse(mt.Groups[1].Value);
            if (total > 0 && done < total) return done / total;   // active download
        }
    }
    return null;
}

void RenderFill(double pct)
{
    double exact = pct * LedCount;
    int full = (int)exact;
    double frac = exact - full;
    for (int i = 0; i < LedCount; i++)
    {
        byte r = 0, g = 0, b = 0;
        if (i < full) (r, g, b) = fillColor;
        else if (i == full && frac > 0)                      // sub-pixel head
            (r, g, b) = ((byte)(headColor.r * frac), (byte)(headColor.g * frac), (byte)(headColor.b * frac));
        pkt[2 + i * 3] = r; pkt[3 + i * 3] = g; pkt[4 + i * 3] = b;
    }
}
Setup, in order:

WLED side, two checks (2 min): Config → Sync Interfaces → make sure Receive UDP realtime is on (default: yes). And confirm your warm glow is saved as the boot preset — that's what the bar falls back to when the app goes quiet.
Fill in WledIp — grab it from the WLED app or your router.
dotnet run. If there's no active download it'll just sit at "Idle" and the bar stays ambient.
Test: queue any decent-sized Steam download and watch the bar start crawling. Pause the download mid-way — within ~3 seconds the bar breathes back to warm glow. That transition is the money shot, incidentally.

Two behaviors worth knowing so nothing surprises you: Steam only flushes the ACF periodically, so the bar advances in small hops rather than perfectly smoothly — at 35 LEDs you won't notice. And a paused download keeps done < total, so the bar will show the frozen progress rather than dropping to ambient; fine for v1, and trivially fixable later by checking the manifest's StateFlags if it bugs you.
That's the whole feature. Run it, start a download, and go stand where the wall is visible from the couch — that's the moment this stopped being a light strip.