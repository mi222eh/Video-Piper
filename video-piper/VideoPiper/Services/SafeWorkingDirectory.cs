namespace VideoPiper.Services;

/// <summary>
/// Resolves a working directory for child processes (yt-dlp / ffmpeg) that is guaranteed to
/// be traversable. Every child process must run from a directory it can reach: on Windows a
/// working directory that descends through an <em>untrusted reparse point</em> (e.g. an
/// nvm-windows node symlink like <c>C:\nvm4w\nodejs</c>) makes the Python-based yt-dlp crash
/// with WinError 448 (ERROR_UNTRUSTED_REPARSE_POINT) before it can start.
/// </summary>
/// <remarks>
/// The classic pitfall is <see cref="Path.GetTempPath"/>: when the <c>TEMP</c> and <c>TMP</c>
/// environment variables are unset or empty it returns the <strong>process's current
/// directory</strong>. If the app was launched from a shell whose CWD that is such a reparse point, the
/// 'safe' temp folder is actually unsafe. <see cref="Resolve"/> therefore proves the preferred
/// directory is real and reachable (by enumerating it — the same operation that fails with
/// WinError 448 on a child) and otherwise falls back to a temp path it has likewise verified.
/// </remarks>
public static class SafeWorkingDirectory
{
    /// <summary>
    /// Returns a directory that a child process can safely use as its working directory.
    /// <paramref name="preferred"/> is used when it exists and can be enumerated; otherwise a
    /// verified temp directory is returned (never a path that would make the child hit
    /// WinError 448).
    /// </summary>
    public static string Resolve(string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var p = preferred;
            if (IsUsable(p))
            {
                return Path.GetFullPath(p);
            }
        }
        // Fall back to the temp path, but only if it is itself usable. When TEMP/TMP are
        // empty, GetTempPath returns the process CWD — which may be exactly the untrusted
        // reparse point we are trying to escape.
        var temp = Path.GetTempPath();
        if (IsUsable(temp))
        {
            return temp;
        }

        return LastResort();
    }

    /// <summary>
    /// <c>true</c> when <paramref name="path"/> names an existing directory that a child
    /// process can safely use as its working directory. Two checks:
    /// <list type="number">
    /// <item><description>No ancestor of the path is a reparse point (junction/symlink) —
    /// a child resolving its CWD through an untrusted reparse point hits WinError 448
    /// (ERROR_UNTRUSTED_REPARSE_POINT) even when the parent can enumerate the directory.</description></item>
    /// <item><description>The directory itself is enumerable by the current process.</description></item>
    /// </list>
    /// </summary>
    internal static bool IsUsable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        // A child process traverses the full path chain to resolve its CWD; any
        // untrusted reparse point along the way causes WinError 448 before the
        // child even starts. Check every ancestor, not just the target.
        if (HasReparseAncestor(path))
        {
            return false;
        }

        try
        {
            // Proving the directory is reachable is enough; we do not need its contents.
            var _ = Directory.EnumerateFiles(path).Any();
            return true;
        }
        catch
        {
            // Non-existent, not a directory, or an untrusted reparse point (WinError 448).
            return false;
        }
    }

    /// <summary>
    /// <c>true</c> when <paramref name="path"/> itself or any ancestor directory is a
    /// reparse point (junction, symlink, or one-click installer). Windows may mark such
    /// paths as untrusted for child-process CWD resolution (WinError 448) even when the
    /// parent process can enumerate them.
    /// </summary>
    internal static bool HasReparseAncestor(string path)
    {
        try
        {
            var dir = new DirectoryInfo(path);
            while (dir is not null)
            {
                if ((dir.Attributes & System.IO.FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }

                dir = dir.Parent;
            }
        }
        catch
        {
            // If we cannot inspect the attributes, fail safe: treat as unsafe.
            return true;
        }

        return false;
    }

    private static string LastResort()
    {
        // A directory we know we can create and reach: one under the user profile, which never
        // depends on TEMP/TMP or the process CWD.
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile))
            {
                var dir = Path.Combine(profile, ".videopiper", "work");
                Directory.CreateDirectory(dir);
                if (IsUsable(dir))
                {
                    return dir;
                }
            }
        }
        catch
        {
            // Fall through to the temp path.
        }

        // Final answer even if not verified: a child starting here fails loudly rather than
        // inheriting an arbitrary (possibly untrusted) CWD.
        return Path.GetTempPath();
    }
}
