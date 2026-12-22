using QuakeStream.Core.Storage;

namespace QuakeStream.Web.Admin;

/// <summary>
/// One value from the settings table, cached in memory: read once on first use, written through on save,
/// and kept in this process only (<see cref="MemoryOnly"/>) when the database cannot be written.
/// </summary>
public sealed class StoredSetting<T>(QuakeDatabase database, string key, T fallback, Action<Exception> loadFailed, Action<Exception> saveFailed)
    where T : class
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Null until loaded or saved.</summary>
    public T? Value { get; private set; }

    /// <summary>True when the last save could not reach the database.</summary>
    public bool MemoryOnly { get; private set; }

    public async Task<T> LoadAsync(CancellationToken ct = default)
    {
        if (Value is { } v)
        {
            return v;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (Value is null)
            {
                try
                {
                    Value = await SettingsTable.LoadAsync<T>(database, key, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    loadFailed(ex);
                }
            }

            return Value ??= fallback;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(T value, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            Value = value;
            MemoryOnly = true;
            try
            {
                MemoryOnly = !await SettingsTable.SaveAsync(database, key, value, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                saveFailed(ex);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
