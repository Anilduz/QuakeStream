using System.Text.RegularExpressions;
using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>
/// The order admins chose by drag and drop for the panel's menus and cards, shared by all admins.
/// Pages render each item with <c>style="order:N"</c> from here, so the saved order shows without a flash.
/// </summary>
public sealed partial class AdminOrder(QuakeDatabase database, ILogger<AdminOrder> logger)
{
    private const string Key = "admin-order";
    public const int MaxKeys = 60;

    private Dictionary<string, string[]> _lists = new(StringComparer.Ordinal);

    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            _lists = new(await SettingsTable.LoadAsync<Dictionary<string, string[]>>(database, Key, ct) ?? [], StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Saved admin order could not be read");
        }
    }

    /// <summary>CSS order for <paramref name="key"/> in <paramref name="list"/>; items not saved yet keep their place after the saved ones.</summary>
    public int Order(string list, string key, int fallback)
    {
        if (_lists.TryGetValue(list, out var keys) && Array.IndexOf(keys, key) is var i and >= 0)
        {
            return i;
        }

        return MaxKeys + fallback;
    }

    public string Style(string list, string key, int fallback) => $"order:{Order(list, key, fallback)}";

    public static bool IsValid(string? list, string[]? keys) =>
        list is not null && NamePattern().IsMatch(list)
        && keys is { Length: > 0 and <= MaxKeys }
        && keys.All(k => k is { Length: > 0 and <= 100 })
        && keys.Distinct(StringComparer.Ordinal).Count() == keys.Length;

    public async Task SaveAsync(string list, string[] keys, CancellationToken ct = default)
    {
        var next = new Dictionary<string, string[]>(_lists, StringComparer.Ordinal) { [list] = keys };
        _lists = next;
        await SettingsTable.SaveAsync(database, Key, next, ct);
    }

    [GeneratedRegex("^[a-z0-9-]{1,40}$")]
    private static partial Regex NamePattern();
}
