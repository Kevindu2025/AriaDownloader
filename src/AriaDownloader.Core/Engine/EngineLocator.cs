namespace AriaDownloader.Core.Engine;

/// <summary>Finds aria2-next.exe next to the app, in the configured path or on PATH.</summary>
public static class EngineLocator
{
    public const string ExecutableName = "aria2-next.exe";

    public static string? Locate(string? configuredPath = null)
    {
        foreach (var candidate in Candidates(configuredPath))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(full))
                {
                    return full;
                }
            }
            catch
            {
                // Ignore malformed candidates.
            }
        }

        return null;
    }

    public static IEnumerable<string> Candidates(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return configuredPath;
        }

        var env = Environment.GetEnvironmentVariable("ARIA2_NEXT_EXE");
        if (!string.IsNullOrWhiteSpace(env))
        {
            yield return env;
        }

        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, ExecutableName);
        yield return Path.Combine(baseDir, "engine", ExecutableName);
        yield return Path.Combine(baseDir, "..", "engine", ExecutableName);

        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(path.Trim(), ExecutableName);
        }
    }
}
