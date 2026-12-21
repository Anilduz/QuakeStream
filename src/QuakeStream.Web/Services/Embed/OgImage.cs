using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using QuakeStream.Core;
using QuakeStream.Web.Localization;
using SkiaSharp;

namespace QuakeStream.Web.Services.Embed;

/// <summary>
/// Share image for one earthquake (1200×630 PNG, the size link previews expect). Drawn with SkiaSharp (MIT);
/// the native library ships for Windows x64 (IIS) and Linux. Fonts are Barlow TTFs embedded in the assembly
/// (SIL OFL, see Fonts/OFL.txt). Rendered images are kept in a size-limited memory cache.
/// </summary>
public sealed class OgImage : IDisposable
{
    public const int Width = 1200;
    public const int Height = 630;

    private readonly MemoryCache _cache;
    private readonly SemaphoreSlim _gate = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
    private readonly SKTypeface _text;
    private readonly SKTypeface _textBold;
    private readonly SKTypeface _numbers;
    private readonly string _host;

    public OgImage(IConfiguration config)
    {
        var limitMb = config.GetValue("OgImage:CacheMegabytes", 32);
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = Math.Max(1, limitMb) * 1024L * 1024L });
        _text = Load("Barlow-Regular.ttf");
        _textBold = Load("Barlow-SemiBold.ttf");
        _numbers = Load("BarlowSemiCondensed-Bold.ttf");
        var baseUrl = config["Site:BaseUrl"];
        _host = Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) ? u.Host : "";
    }

    private static SKTypeface Load(string file)
    {
        using var stream = typeof(OgImage).Assembly.GetManifestResourceStream("QuakeStream.Web.Fonts." + file)
            ?? throw new InvalidOperationException($"Embedded font {file} is missing.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        using var data = SKData.CreateCopy(ms.ToArray());
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"Font {file} could not be loaded.");
    }

    /// <summary>PNG bytes for the event; cached per event, revision and language.</summary>
    public async Task<byte[]> GetAsync(Earthquake q, string lang, CancellationToken ct)
    {
        var key = string.Join('|', q.Id, lang, q.Magnitude.ToString("R", CultureInfo.InvariantCulture), q.DepthKm.ToString("R", CultureInfo.InvariantCulture), q.Location, q.OccurredAt.UtcTicks);
        if (_cache.TryGetValue(key, out byte[]? hit) && hit is not null)
        {
            return hit;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(key, out hit) && hit is not null)
            {
                return hit;
            }

            var png = Render(q, lang);
            _cache.Set(key, png, new MemoryCacheEntryOptions { Size = png.Length, SlidingExpiration = TimeSpan.FromHours(6) });
            return png;
        }
        finally
        {
            _gate.Release();
        }
    }

    // Night-watch palette from css/theme.css (dark theme): previews sit on white and dark timelines alike.
    private static readonly SKColor Paper = SKColor.Parse("#0d171e");
    private static readonly SKColor Sheet = SKColor.Parse("#122029");
    private static readonly SKColor Ink = SKColor.Parse("#e3eaee");
    private static readonly SKColor Ink2 = SKColor.Parse("#93a4af");
    private static readonly SKColor Ink3 = SKColor.Parse("#6d7f8a");
    private static readonly SKColor Rule = SKColor.Parse("#2f4553");
    private static readonly SKColor Trace = SKColor.Parse("#86b8e2");

    private static SKColor SeverityColor(QuakeSeverity s) => s switch
    {
        QuakeSeverity.Major => SKColor.Parse("#ff5a4a"),
        QuakeSeverity.Strong => SKColor.Parse("#ff8a3d"),
        QuakeSeverity.Light => SKColor.Parse("#f0c03c"),
        _ => SKColor.Parse("#8aa1b1"),
    };

    internal byte[] Render(Earthquake q, string lang)
    {
        var en = lang == L10n.En;
        var culture = L10n.Culture(lang);
        var sev = SeverityColor(q.Severity);
        var time = L10n.LocalTime(q.OccurredAt, lang);
        var when = time.ToString("d MMMM yyyy, HH:mm", culture) + " " + L10n.TimeZoneLabel(lang);
        var depth = string.Format(culture, en ? "Depth {0:0.#} km" : "Derinlik {0:0.#} km", q.DepthKm);
        var mag = q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture);
        const float left = 88;
        const float right = Width - 64;

        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(Paper);
        using var fill = new SKPaint { IsAntialias = true };

        // Severity band on the left edge and a quiet sheet behind the text.
        fill.Color = Sheet;
        c.DrawRect(24, 24, Width - 48, Height - 48, fill);
        fill.Color = sev;
        c.DrawRect(24, 24, 14, Height - 48, fill);

        // Seismogram trace across the top right, its swing growing with the magnitude.
        using (var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = Trace, StrokeJoin = SKStrokeJoin.Round })
        using (var path = new SKPath())
        {
            var pts = Wiggle(q, 640, 1110, 140, Math.Clamp((float)q.Magnitude / 7f, 0.2f, 1f) * 70);
            path.MoveTo(pts[0]);
            for (var i = 1; i < pts.Length; i++)
            {
                path.LineTo(pts[i]);
            }

            c.DrawPath(path, stroke);
        }

        using var label = new SKFont(_textBold, 30);
        using var big = new SKFont(_numbers, 250);
        using var place = new SKFont(_textBold, 58);
        using var meta = new SKFont(_text, 34);
        using var brand = new SKFont(_textBold, 40);
        using var host = new SKFont(_text, 30);

        // y values are baselines.
        Text(c, (en ? "EARTHQUAKE" : "DEPREM") + " · " + q.MagnitudeType.ToUpperInvariant(), left, 100, label, Ink2, fill);
        Text(c, mag, left - 8, 320, big, sev, fill);

        var lines = Wrap(L10n.Place(q, lang), place, right - left - 30, 2);
        for (var i = 0; i < lines.Count; i++)
        {
            Text(c, lines[i], left, 398 + i * 62, place, Ink, fill);
        }

        Text(c, Fit($"{when}  ·  {depth}  ·  {q.Provider}", meta, right - left), left, 508, meta, Ink2, fill);

        fill.Color = Rule;
        c.DrawRect(left, 527, right - left, 2, fill);
        Text(c, L10n.AppName(lang), left, 586, brand, Ink, fill);
        if (_host.Length > 0)
        {
            fill.Color = Ink3;
            c.DrawText(_host, right, 584, SKTextAlign.Right, host, fill);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Text(SKCanvas c, string s, float x, float y, SKFont font, SKColor color, SKPaint paint)
    {
        paint.Color = color;
        c.DrawText(s, x, y, SKTextAlign.Left, font, paint);
    }

    /// <summary>Cuts the text with an ellipsis so it fits the width.</summary>
    private static string Fit(string s, SKFont font, float width)
    {
        if (font.MeasureText(s) <= width)
        {
            return s;
        }

        while (s.Length > 1 && font.MeasureText(s + "…") > width)
        {
            s = s[..^1];
        }

        return s.TrimEnd() + "…";
    }

    /// <summary>Word wrap into at most <paramref name="maxLines"/> lines; the last one gets an ellipsis if needed.</summary>
    private static List<string> Wrap(string s, SKFont font, float width, int maxLines)
    {
        var lines = new List<string>();
        var line = "";
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var next = line.Length == 0 ? words[i] : line + " " + words[i];
            if (font.MeasureText(next) <= width || line.Length == 0)
            {
                line = next;
                continue;
            }

            if (lines.Count == maxLines - 1)
            {
                lines.Add(Fit(string.Join(' ', new[] { line }.Concat(words[i..])), font, width));
                return lines;
            }

            lines.Add(line);
            line = words[i];
        }

        if (line.Length > 0)
        {
            lines.Add(Fit(line, font, width));
        }

        return lines;
    }

    /// <summary>A deterministic wiggle (same event, same picture): quiet, a burst, then decay.</summary>
    private static SKPoint[] Wiggle(Earthquake q, float x0, float x1, float midY, float amplitude)
    {
        var seed = 17;
        foreach (var ch in q.Id)
        {
            seed = unchecked(seed * 31 + ch);
        }

        var rnd = new Random(seed);
        const int n = 90;
        var points = new SKPoint[n];
        for (var i = 0; i < n; i++)
        {
            var t = i / (float)(n - 1);
            var envelope = t < 0.3f ? 0.06f : (float)Math.Exp(-(t - 0.3f) * 5.5f);
            var swing = (i % 2 == 0 ? 1 : -1) * envelope * amplitude * (0.45f + 0.55f * (float)rnd.NextDouble());
            points[i] = new SKPoint(x0 + t * (x1 - x0), midY + swing);
        }

        return points;
    }

    public void Dispose()
    {
        _cache.Dispose();
        _gate.Dispose();
        _text.Dispose();
        _textBold.Dispose();
        _numbers.Dispose();
    }
}
