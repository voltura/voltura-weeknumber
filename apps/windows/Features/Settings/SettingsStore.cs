using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VolturaWeekNumber.Features.Settings;

public sealed class SettingsStore(string directory) : IDisposable
{
    public const int MaximumBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
    private readonly SemaphoreSlim _gate = new(1, 1);
    public string DirectoryPath { get; } = directory;
    public string FilePath => Path.Combine(DirectoryPath, "settings.json");
    public AppSettings Current { get; private set; } = new();
    public async Task LoadAsync()
    {
        await _gate.WaitAsync();

        try
        {
            Current = await ReadAsync(FilePath);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // A missing file is normal on first use. Access errors must enter recovery.
            Current = new();
        }
        finally
        {
            _gate.Release();
        }
    }

    public static async Task<AppSettings> ReadAsync(string path)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            true
        );

        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException("Settings file is too large.");
        }

        var bytes = new byte[MaximumBytes + 1];
        var count = 0;

        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count));

            if (read == 0)
            {
                break;
            }

            count += read;
        }

        if (count > MaximumBytes)
        {
            throw new InvalidDataException("Settings file is too large.");
        }

        var start = bytes.AsSpan(0, count).StartsWith(Encoding.UTF8.Preamble)
            ? Encoding.UTF8.Preamble.Length
            : 0;
        var content = JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(start, count - start), JsonOptions);

        if (content.ValueKind != JsonValueKind.Object || content.GetPropertyCount() == 0)
        {
            throw new InvalidDataException("Settings must contain a nonempty object.");
        }

        var settings = content.Deserialize<AppSettings>(JsonOptions)!;

        settings.Validate();

        return settings;
    }

    public async Task SaveAsync(AppSettings settings)
    {
        settings.Validate();
        await _gate.WaitAsync();

        try
        {
            await WriteAsync(FilePath, settings);
            Current = settings;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static async Task WriteAsync(string path, AppSettings settings)
    {
        settings.Validate();

        var full = Path.GetFullPath(path);

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        var temporary = full + "." + Guid.NewGuid().ToString("N") + ".pending";

        try
        {
            await using (
                var file = new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.Asynchronous | FileOptions.WriteThrough
                )
            )
            {
                await JsonSerializer.SerializeAsync(file, settings, JsonOptions);
                await file.FlushAsync();
            }

            File.Move(temporary, full, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public void Dispose() => _gate.Dispose();
}
