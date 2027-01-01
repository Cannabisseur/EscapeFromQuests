using System.Text.Json;
using System.Text.Json.Serialization;

namespace TarkovApp.Data.Download;

/// <summary>One endpoint's local copy: the trimmed payload and what is needed to ask for a newer one.</summary>
internal sealed class StoredPayload<T>
{
    public int FormatVersion { get; set; }
    public string? Source { get; set; }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
    public int Count { get; set; }
    public T? Data { get; set; }
}

/// <summary>The head of a stored copy, read without building its data.</summary>
internal sealed class StoredHeader
{
    public int FormatVersion { get; set; }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
    public int Count { get; set; }
}

internal static class PayloadStore
{
    /// <summary>Raise this when the trimmed form changes, so that every endpoint is downloaded again.</summary>
    public const int FormatVersion = 7;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static StoredHeader? TryReadHeader(string path) => TryRead<StoredHeader>(path);

    public static StoredPayload<T>? TryReadPayload<T>(string path) => TryRead<StoredPayload<T>>(path);

    /// <summary>Writes beside the target and renames, so a reader sees the old file or the new one, never half.</summary>
    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            {
                JsonSerializer.Serialize(stream, value, Json);
            }

            Replace(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static T? TryRead<T>(string path)
        where T : class
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream, Json);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null; // Treated as no copy: the next refresh downloads it again.
        }
    }

    private static void Replace(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception error) when (attempt < 4 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50 * (attempt + 1)); // Someone is reading the old copy.
            }
        }
    }
}
