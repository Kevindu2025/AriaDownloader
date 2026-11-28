using System.Text.Json;
using System.Text.Json.Serialization;

namespace AriaDownloader.Core.Engine;

/// <summary>
/// Where the currently running engine can be found. It is written after a
/// successful start and deleted when the engine is stopped, so the next UI
/// launch can adopt a detached engine instead of spawning a second one.
/// </summary>
public sealed class EngineRuntimeState
{
    public const string FileName = "runtime.json";

    public int Pid { get; set; }

    public int Port { get; set; }

    public string Secret { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; }

    [JsonIgnore]
    public bool IsValid => Pid > 0 && Port is > 0 and <= 65535 && Secret.Length > 0;

    public static string PathFor(string stateDirectory) => Path.Combine(stateDirectory, FileName);

    public static EngineRuntimeState? TryRead(string stateDirectory)
    {
        var path = PathFor(stateDirectory);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var state = JsonSerializer.Deserialize<EngineRuntimeState>(File.ReadAllText(path), JsonOptions);
            return state is { IsValid: true } ? state : null;
        }
        catch
        {
            // A truncated file (crash during write) is as good as no file.
            return null;
        }
    }

    /// <summary>Writes the state atomically (temp file + rename).</summary>
    public void Write(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        var path = PathFor(stateDirectory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    public static void Delete(string stateDirectory)
    {
        try
        {
            File.Delete(PathFor(stateDirectory));
        }
        catch
        {
            // Nothing useful to do if the file is locked.
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
}
