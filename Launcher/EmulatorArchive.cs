using System.Text.RegularExpressions;

namespace Launcher;

internal record EmulatorBuild(string Version, string Channel, string Architecture, string Build,
    string Url, string Sha256)
{
    public string Label => $"{Version}   ·   {Channel}";
    public bool Tools => Channel == "Classic SDK Tools";
    public string Details => Tools ? "Windows SDK Tools " + Version + " (classic emulator)" : $"Windows {(Architecture == "aarch64" ? "ARM64" : Architecture)}   ·   Build {Build}";
}

internal static class EmulatorArchive
{
    public const string Source = "https://developer.android.com/studio/emulator_archive?hl=en";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly Regex Link = new(
        @"https://(?:redirector|edgedl\.me)\.gvt1\.com/edgedl/android/repository/(emulator[-_]windows_(x64|aarch64)-(\d+)\.zip)");
    private static readonly Regex Header = new(@"Android Emulator (?:\(Preview\) )?\(([\d.]+)\)\s+(\w+)");

    internal static EmulatorBuild[] Catalog(IEnumerable<EmulatorBuild> remote) =>
        remote.Concat(Bundled()).Append(AndroidSdk.ClassicTools)
            .DistinctBy(b => (b.Build,b.Architecture,b.Tools ? b.Version : ""))
            .OrderByDescending(b => Version.TryParse(b.Version.Contains('.') ? b.Version : b.Version + ".0",
                out var version) ? version : null)
            .ThenByDescending(b => long.TryParse(b.Build, out var build) ? build : 0)
            .ToArray();

    public static IEnumerable<EmulatorBuild> Bundled()
    {
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Emulators.csv")).Skip(1))
        {
            var row = line.Split(',');
            if (row.Length == 6 && row[4].Length > 0 &&
                (Link.Match(row[4]).Value == row[4] ||
                 Regex.IsMatch(row[4], @"^https://dl\.google\.com/android/repository/(tools_r[\d.]+-windows|emulator[-_]windows(?:_(x64|aarch64))?-\d+)\.zip$")))
                yield return new(row[0],row[1],row[2],row[3],row[4],row[5]);
        }
    }

    internal static IEnumerable<EmulatorBuild> Parse(string html)
    {
        foreach (var block in html.Split("class=\"expand-control\">"))
        {
            var header = Header.Match(block);
            if (!header.Success) continue;
            foreach (Match link in Link.Matches(block))
            {
                var hash = Regex.Match(block, @"([a-fA-F0-9]{64})\s+" + Regex.Escape(link.Groups[1].Value));
                if (hash.Success)
                    yield return new(header.Groups[1].Value,header.Groups[2].Value,link.Groups[2].Value,
                        link.Groups[3].Value,link.Value,hash.Groups[1].Value);
            }
        }
    }

    public static async Task<EmulatorBuild[]> Fetch(CancellationToken token)
    {
        var page = await Http.GetStringAsync(Source, token);
        var frame = Regex.Match(page, @"https://developer\.android\.com/frame/studio/emulator_archive_[a-f0-9]+\.frame");
        if (!frame.Success) throw new IOException("Archive format changed.");
        var html = await Http.GetStringAsync(frame.Value, token);
        var builds = Parse(html).DistinctBy(x => x.Url).ToArray();
        if (builds.Length == 0) throw new IOException("No Windows builds found.");
        return builds;
    }
}
