using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class SafeWorkingDirectoryTests
{
    private string _tempRoot = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "VideoPiperTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void Resolve_ExistingDirectory_ReturnsItsFullPath()
    {
        var result = SafeWorkingDirectory.Resolve(_tempRoot);
        Assert.AreEqual(Path.GetFullPath(_tempRoot), result);
    }

    [TestMethod]
    public void Resolve_MissingDirectory_FallsBackToUsableDirectory()
    {
        var missing = Path.Combine(_tempRoot, "does-not-exist", "deeper");
        var result = SafeWorkingDirectory.Resolve(missing);

        Assert.AreNotEqual(Path.GetFullPath(missing), result);
        Assert.IsTrue(Directory.Exists(result), $"fallback {result} should exist");
        Assert.IsTrue(SafeWorkingDirectory.IsUsable(result), $"fallback {result} should be usable");
    }

    [TestMethod]
    public void Resolve_NullPreferred_FallsBackToUsableDirectory()
    {
        var result = SafeWorkingDirectory.Resolve(null);
        Assert.IsTrue(Directory.Exists(result), $"fallback {result} should exist");
        Assert.IsTrue(SafeWorkingDirectory.IsUsable(result), $"fallback {result} should be usable");
    }

    [TestMethod]
    public void IsUsable_ExistingDirectory_ReturnsTrue()
    {
        Assert.IsTrue(SafeWorkingDirectory.IsUsable(_tempRoot));
    }

    [TestMethod]
    public void IsUsable_NonExistentAndFilePaths_ReturnFalse()
    {
        Assert.IsFalse(SafeWorkingDirectory.IsUsable(null));
        Assert.IsFalse(SafeWorkingDirectory.IsUsable(string.Empty));
        Assert.IsFalse(SafeWorkingDirectory.IsUsable(Path.Combine(_tempRoot, "nope")));

        var file = Path.Combine(_tempRoot, "a.txt");
        File.WriteAllText(file, "x");
        Assert.IsFalse(SafeWorkingDirectory.IsUsable(file), "a file is not a usable working directory");
    }

    [TestMethod]
    public void HasReparseAncestor_NormalPath_ReturnsFalse()
    {
        // A normal temp path has no reparse-point ancestors.
        Assert.IsFalse(SafeWorkingDirectory.HasReparseAncestor(_tempRoot));
    }

    [TestMethod]
    public void HasReparseAncestor_PathUnderJunction_ReturnsTrue()
    {
        // Create a junction and verify detection. Skip on platforms without symlink support.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var target = Path.Combine(_tempRoot, "junction-target");
        Directory.CreateDirectory(target);
        var link = Path.Combine(_tempRoot, "junction-link");
        try
        {
            // Create a directory junction (no admin required on Windows).
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.WaitForExit();
            if (p.ExitCode != 0)
            {
                // Junction creation failed (permissions, etc.) — skip.
                return;
            }

            Assert.IsTrue(SafeWorkingDirectory.HasReparseAncestor(link), "junction itself should be detected");
            Assert.IsTrue(SafeWorkingDirectory.HasReparseAncestor(Path.Combine(link, "child")), "child of junction should be detected");
            Assert.IsFalse(SafeWorkingDirectory.IsUsable(link), "IsUsable should reject a path under a junction");
        }
        finally
        {
            try { Directory.Delete(link); } catch { }
            try { Directory.Delete(target, recursive: true); } catch { }
        }
    }
}
