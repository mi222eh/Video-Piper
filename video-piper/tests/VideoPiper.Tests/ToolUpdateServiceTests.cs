using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class ToolUpdateServiceTests
{
    [TestMethod]
    public void IsNewerVersion_MissingCurrent_ReturnsTrue()
    {
        Assert.IsTrue(ToolUpdateService.IsNewerVersion(null, "2026.08.19"));
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("", "2026.08.19"));
    }

    [TestMethod]
    public void IsNewerVersion_UnparseableCurrent_ReturnsTrue()
    {
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("not a version", "2026.08.19"));
    }

    [TestMethod]
    public void IsNewerVersion_UnparseableCandidate_ReturnsFalse()
    {
        Assert.IsFalse(ToolUpdateService.IsNewerVersion("2026.08.19", "not a version"));
    }

    [TestMethod]
    public void IsNewerVersion_CandidateIsNewer_ReturnsTrue()
    {
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("2026.07.04", "2026.08.19"));
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("7.1", "7.2"));
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("2026.08.19", "2026.08.20"));
    }

    [TestMethod]
    public void IsNewerVersion_CandidateIsOlderOrEqual_ReturnsFalse()
    {
        Assert.IsFalse(ToolUpdateService.IsNewerVersion("2026.08.19", "2026.07.04"));
        Assert.IsFalse(ToolUpdateService.IsNewerVersion("2026.08.19", "2026.08.19"));
        Assert.IsFalse(ToolUpdateService.IsNewerVersion("7.1", "7.1"));
    }

    [TestMethod]
    public void IsNewerVersion_DiffersInLength_ReturnsTrueWhenCandidateLonger()
    {
        // 7.1 vs 7.1.1 — the longer candidate is newer.
        Assert.IsTrue(ToolUpdateService.IsNewerVersion("7.1", "7.1.1"));
        Assert.IsFalse(ToolUpdateService.IsNewerVersion("7.1.1", "7.1"));
    }

    [TestMethod]
    public void TryParseVersion_Empty_ReturnsFalse()
    {
        Assert.IsFalse(ToolUpdateService.TryParseVersion(null, out _));
        Assert.IsFalse(ToolUpdateService.TryParseVersion("", out _));
        Assert.IsFalse(ToolUpdateService.TryParseVersion("abc", out _));
    }

    [TestMethod]
    public void TryParseVersion_FfmpegHeader_ReturnsParts()
    {
        Assert.IsTrue(ToolUpdateService.TryParseVersion("ffmpeg version 7.1-full_build Copyright (c) 2000-2025", out var parts));
        CollectionAssert.AreEqual(new[] { 7, 1 }, parts);
    }

    [TestMethod]
    public void FormatVersion_YtDlpOutput_ReturnsVersion()
    {
        Assert.AreEqual("2026.08.19", ToolUpdateService.FormatVersion("2026.08.19"));
    }

    [TestMethod]
    public void FormatVersion_FfmpegOutput_ReturnsVersion()
    {
        Assert.AreEqual("7.1", ToolUpdateService.FormatVersion("ffmpeg version 7.1-full_build Copyright (c) 2000-2025 the FFmpeg developers"));
    }

    [TestMethod]
    public void FormatVersion_NoVersion_ReturnsToDetect()
    {
        Assert.IsNull(ToolUpdateService.FormatVersion(null));
        Assert.IsNull(ToolUpdateService.FormatVersion("no version here"));
    }
}
