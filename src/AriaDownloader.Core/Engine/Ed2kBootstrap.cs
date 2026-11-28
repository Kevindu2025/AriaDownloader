namespace AriaDownloader.Core.Engine;

/// <summary>
/// aria2-next starts ED2K with no servers and no Kad contacts, so a fresh
/// install finds no sources at all. The app ships a small <c>server.met</c> and
/// <c>nodes.dat</c>; they are copied to the engine state directory on first
/// start. Existing files are never overwritten, so a user can replace them with
/// a fresher list (or delete them to let the bundled copy come back).
/// </summary>
public static class Ed2kBootstrap
{
    public const string ServerListFileName = "server.met";
    public const string NodeListFileName = "nodes.dat";

    public static string DirectoryFor(string stateDirectory)
        => Path.Combine(stateDirectory, "ed2k");

    /// <summary>Copies the bundled ED2K data into <paramref name="stateDirectory"/>.</summary>
    /// <returns>The directory that holds the effective server and node lists.</returns>
    public static string EnsureInstalled(string bundledDirectory, string stateDirectory)
    {
        var target = DirectoryFor(stateDirectory);
        Directory.CreateDirectory(target);

        CopyIfMissing(Path.Combine(bundledDirectory, ServerListFileName), Path.Combine(target, ServerListFileName));
        CopyIfMissing(Path.Combine(bundledDirectory, NodeListFileName), Path.Combine(target, NodeListFileName));
        return target;
    }

    private static void CopyIfMissing(string source, string destination)
    {
        try
        {
            if (File.Exists(source) && !File.Exists(destination))
            {
                File.Copy(source, destination);
            }
        }
        catch (IOException)
        {
            // A locked/partially written file only disables ED2K bootstrap for
            // this run; the engine still starts.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
