namespace NyPrinter.Update;

/// <summary>Remplace les fichiers avec sauvegarde, puis revient en arrière au moindre échec.</summary>
public static class Installer
{
    /// <param name="startNewVersion">Retourne vrai si la nouvelle version a confirmé son démarrage.</param>
    public static void Install(string staging, string target, string backup, Func<bool> startNewVersion, int lockRetries = 20)
    {
        var files = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(staging, f)).ToList();
        foreach (var file in files) { RefuseLinks(target, file); }

        // Fichiers verrouillés ou droits insuffisants : abandon avant toute modification.
        foreach (var existing in files.Select(f => Path.Combine(target, f)).Where(File.Exists))
        {
            for (var attempt = 1; ; attempt++)
            {
                try { using var probe = new FileStream(existing, FileMode.Open, FileAccess.ReadWrite, FileShare.None); break; }
                catch (IOException) when (attempt < lockRetries) { Thread.Sleep(500); }
            }
        }

        var added = new List<string>();
        var saved = new List<string>();
        foreach (var file in files.Where(f => File.Exists(Path.Combine(target, f))))
        {
            Copy(Path.Combine(target, file), Path.Combine(backup, file));
            saved.Add(file);
        }

        try
        {
            foreach (var file in files)
            {
                if (!saved.Contains(file)) { added.Add(file); }
                Copy(Path.Combine(staging, file), Path.Combine(target, file));
            }
            if (!startNewVersion()) { throw new InvalidOperationException("The new version did not start."); }
        }
        catch (Exception cause)
        {
            var failures = new List<string>();
            foreach (var file in added.Concat(saved))
            {
                try
                {
                    if (saved.Contains(file)) { Copy(Path.Combine(backup, file), Path.Combine(target, file)); }
                    else { File.Delete(Path.Combine(target, file)); }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(file); }
            }
            if (failures.Count > 0) { throw new IOException($"Restore incomplete ({string.Join(", ", failures)}). Backup: {backup}", cause); }
            throw;
        }
    }

    private static void RefuseLinks(string target, string relative)
    {
        var path = target;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            if ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"Link refused: {path}");
            }
        }
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, true);
    }
}
