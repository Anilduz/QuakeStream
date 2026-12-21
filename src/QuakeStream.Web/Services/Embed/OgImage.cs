using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using QuakeStream.Core;
using QuakeStream.Web.Localization;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace QuakeStream.Web.Services.Embed;

/// <summary>
/// Share image for one earthquake (1200×630 PNG, the size link previews expect). Drawn with
/// SixLabors.ImageSharp: fully managed, so it runs the same on Windows IIS and Linux without
/// System.Drawing or native libraries. Fonts are Barlow TTFs embedded in the assembly (SIL OFL, see Fonts/OFL.txt).
/// Rendered images are kept in a size-limited memory cache.
/// </summary>
public sealed class OgImage : IDisposable
{
    public const int Width = 1200;
    public const int Height = 630;

    private readonly MemoryCache _cache;
    private readonly SemaphoreSlim _gate = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
    private readonly FontFamily _text;
    private readonly FontFamily _textBold;
    private readonly FontFamily _numbers;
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

    /// <summary>One face per collection, so each family holds exactly the weight it was loaded for.</summary>
    private static FontFamily Load(string file)
    {
        var fonts = new FontCollection();
        using var stream = typeof(OgImage).Assembly.GetManifestResourceStream("QuakeStream.Web.Fonts." + file)
            ?? throw new InvalidOperationException($"Embedded font {file} is missing.");
        return fonts.Add(stream);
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
    private static readonly Color Paper = Color.ParseHex("#0d171e");
    private static readonly Color Sheet = Color.ParseHex("#122029");
    private static readonly Color Ink = Color.ParseHex("#e3eaee");
    private static readonly Color Ink2 = Color.ParseHex("#93a4af");
    private static readonly Color Ink3 = Color.ParseHex("#6d7f8a");
    private static readonly Color Rule = Color.ParseHex("#2f4553");
    private static readonly Color Trace = Color.ParseHex("#86b8e2");

    private static Color SeverityColor(QuakeSeverity s) => s switch
    {
        QuakeSeverity.Major => Color.ParseHex("#ff5a4a"),
        QuakeSeverity.Strong => Color.ParseHex("#ff8a3d"),
        QuakeSeverity.Light => Color.ParseHex("#f0c03c"),
        _ => Color.ParseHex("#8aa1b1"),
    };

    internal byte[] Render(Earthquake q, string lang)
    {
        var en = lang == L10n.En;
        var culture = L10n.Culture(lang);
        var sev = SeverityColor(q.Severity);
        var time = L10n.LocalTime(q.OccurredAt, lang);
        var when = time.ToString(en ? "d MMMM yyyy, HH:mm" : "d MMMM yyyy, HH:mm", culture) + " " + L10n.TimeZoneLabel(lang);
        var depth = string.Format(culture, en ? "Depth {0:0.#} km" : "Derinlik {0:0.#} km", q.DepthKm);
        var mag = q.Magnitude.ToString("0.0", CultureInfo.InvariantCulture);
        const float left = 88;

        var label = Face(_text, 30);
        var labelBold = Face(_textBold, 30);
        var big = Face(_numbers, 250);
        var placeFont = Face(_textBold, 58);
        var meta = Face(_text, 34);
        var brand = Face(_textBold, 40);

        using var image = new Image<Rgba32>(Width, Height, Paper.ToPixel<Rgba32>());
        image.Mutate(ctx => ctx.Paint(canvas =>
        {
            // Severity band on the left edge and a quiet sheet behind the text.
            canvas.Fill(Brushes.Solid(Sheet), new Rectangle(24, 24, Width - 48, Height - 48));
            canvas.Fill(Brushes.Solid(sev), new Rectangle(24, 24, 14, Height - 48));

            // Seismogram trace across the top right, its swing growing with the magnitude.
            canvas.DrawLine(Pens.Solid(Trace, 3), Wiggle(q, 640, 1110, 140, Math.Clamp((float)q.Magnitude / 7f, 0.2f, 1f) * 70));

            canvas.DrawText(new RichTextOptions(labelBold) { Origin = new PointF(left, 70) },
                (en ? "EARTHQUAKE" : "DEPREM") + " · " + q.MagnitudeType.ToUpperInvariant(), Brushes.Solid(Ink2), null);

            canvas.DrawText(new RichTextOptions(big) { Origin = new PointF(left - 8, 82) }, mag, Brushes.Solid(sev), null);

            canvas.DrawText(new RichTextOptions(placeFont)
            {
                Origin = new PointF(left, 345),
                WrappingLength = Width - left - 90,
                MaxLines = 2,
                TextEllipsis = TextEllipsis.Standard,
                LineSpacing = 1.05f,
            }, L10n.Place(q, lang), Brushes.Solid(Ink), null);

            canvas.DrawText(new RichTextOptions(meta) { Origin = new PointF(left, 478), WrappingLength = Width - left - 90, MaxLines = 1, TextEllipsis = TextEllipsis.Standard },
                $"{when}  ·  {depth}  ·  {q.Provider}", Brushes.Solid(Ink2), null);

            canvas.DrawLine(Pens.Solid(Rule, 2), new PointF(left, 528), new PointF(Width - 64, 528));
            canvas.DrawText(new RichTextOptions(brand) { Origin = new PointF(left, 546) }, L10n.AppName(lang), Brushes.Solid(Ink), null);
            if (_host.Length > 0)
            {
                canvas.DrawText(new RichTextOptions(label)
                {
                    Origin = new PointF(Width - 64, 552),
                    HorizontalAlignment = HorizontalAlignment.Right,
                }, _host, Brushes.Solid(Ink3), null);
            }
        }));

        using var ms = new MemoryStream(64 * 1024);
        image.SaveAsPng(ms, new PngEncoder { CompressionLevel = PngCompressionLevel.BestSpeed });
        return ms.ToArray();
    }

    private static Font Face(FontFamily family, float size) => family.CreateFont(size, family.GetAvailableStyles().Span[0]);

    /// <summary>A deterministic wiggle (same event, same picture): quiet, a burst, then decay.</summary>
    private static PointF[] Wiggle(Earthquake q, float x0, float x1, float midY, float amplitude)
    {
        var seed = 17;
        foreach (var c in q.Id)
        {
            seed = unchecked(seed * 31 + c);
        }

        var rnd = new Random(seed);
        const int n = 90;
        var points = new PointF[n];
        for (var i = 0; i < n; i++)
        {
            var t = i / (float)(n - 1);
            var envelope = t < 0.3f ? 0.06f : (float)Math.Exp(-(t - 0.3f) * 5.5f);
            var swing = (i % 2 == 0 ? 1 : -1) * envelope * amplitude * (0.45f + 0.55f * (float)rnd.NextDouble());
            points[i] = new PointF(x0 + t * (x1 - x0), midY + swing);
        }

        return points;
    }

    public void Dispose()
    {
        _cache.Dispose();
        _gate.Dispose();
    }
}
