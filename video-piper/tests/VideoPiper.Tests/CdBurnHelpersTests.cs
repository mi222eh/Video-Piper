using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class CdBurnHelpersTests
{
    [TestMethod]
    public void SanitizeDiscName_Null_ReturnsMUSIC()
    {
        Assert.AreEqual("MUSIC", CdBurnHelpers.SanitizeDiscName(null));
    }

    [TestMethod]
    public void SanitizeDiscName_Whitespace_ReturnsMUSIC()
    {
        Assert.AreEqual("MUSIC", CdBurnHelpers.SanitizeDiscName("   "));
    }

    [TestMethod]
    public void SanitizeDiscName_StripsIllegalChars_Uppercases_AndCapsAt32()
    {
        var result = CdBurnHelpers.SanitizeDiscName("Music! (2026) — Test");
        Assert.IsTrue(result.Length <= 32);
        Assert.IsTrue(result.All(ch => !char.IsControl(ch) && "<>:\"/|?*".IndexOf(ch) < 0));
        Assert.AreEqual(result, result.ToUpperInvariant());
        Assert.IsFalse(string.IsNullOrWhiteSpace(result));
    }

    [TestMethod]
    public void SanitizeDiscName_TooLong_TruncatedTo32()
    {
        var result = CdBurnHelpers.SanitizeDiscName(new string('A', 100));
        Assert.AreEqual(32, result.Length);
    }

    [TestMethod]
    public void FormatFileSize_Zero_Returns0B()
    {
        Assert.AreEqual("0 B", CdBurnHelpers.FormatFileSize(0));
    }

    [TestMethod]
    public void FormatFileSize_Small_ReturnsBytes()
    {
        Assert.AreEqual("1023 B", CdBurnHelpers.FormatFileSize(1023));
    }

    [TestMethod]
    public void FormatFileSize_Kilobyte_Returns1kB()
    {
        Assert.AreEqual("1 kB", CdBurnHelpers.FormatFileSize(1024));
    }

    [TestMethod]
    public void FormatFileSize_Megabyte_Returns1DecimalMB()
    {
        Assert.AreEqual("1,0 MB", CdBurnHelpers.FormatFileSize(1048576));
    }

    [TestMethod]
    public void FormatFileSize_Gigabyte_Returns1DecimalGB()
    {
        Assert.AreEqual("1,4 GB", CdBurnHelpers.FormatFileSize(1474927552));
    }

    [TestMethod]
    public void GetAvailableFreeSpace_TempDrive_ReturnsNonNegative()
    {
        var free = CdBurnHelpers.GetAvailableFreeSpace(Path.GetTempPath());

        Assert.IsNotNull(free, "the temp drive should be readable in a test environment");
        Assert.IsTrue(free!.Value >= 0);
    }

    [TestMethod]
    public void HasEnoughFreeSpace_ZeroRequired_ReturnsTrue()
    {
        Assert.IsTrue(CdBurnHelpers.HasEnoughFreeSpace(Path.GetTempPath(), 0));
    }

    [TestMethod]
    public void HasEnoughFreeSpace_OneByte_ReturnsTrue()
    {
        // Any usable test drive has at least one byte free.
        Assert.IsTrue(CdBurnHelpers.HasEnoughFreeSpace(Path.GetTempPath(), 1));
    }

    [TestMethod]
    public void HasEnoughFreeSpace_BeyondFreeSpace_ReturnsFalse()
    {
        var temp = Path.GetTempPath();
        var free = new DriveInfo(new DirectoryInfo(temp).Root.FullName).AvailableFreeSpace;

        Assert.IsFalse(CdBurnHelpers.HasEnoughFreeSpace(temp, free + 1));
    }

    [TestMethod]
    public void MapMediaState_KnownValues_MapToExpectedStates()
    {
        Assert.AreEqual(CdBurnState.Ready, CdBurnHelpers.MapMediaState(1).State);
        Assert.AreEqual(CdBurnState.DiscFull, CdBurnHelpers.MapMediaState(2).State);
        Assert.AreEqual(CdBurnState.DiscFull, CdBurnHelpers.MapMediaState(3).State);
        Assert.AreEqual(CdBurnState.DiscReadOnly, CdBurnHelpers.MapMediaState(4).State);
        Assert.AreEqual(CdBurnState.NotBlank, CdBurnHelpers.MapMediaState(5).State);
        Assert.AreEqual(CdBurnState.UnsupportedMedia, CdBurnHelpers.MapMediaState(6).State);
        Assert.AreEqual(CdBurnState.UnsupportedMedia, CdBurnHelpers.MapMediaState(7).State);
        Assert.AreEqual(CdBurnState.NoMedia, CdBurnHelpers.MapMediaState(8).State);
    }

    [TestMethod]
    public void MapMediaState_UnknownValues_AreBlockedWithReason()
    {
        foreach (var value in new[] { 0, 99, -1, int.MaxValue })
        {
            var (state, reason) = CdBurnHelpers.MapMediaState(value);
            Assert.AreEqual(CdBurnState.UnsupportedMedia, state, $"value {value}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(reason), $"value {value}");
        }
    }

    [TestMethod]
    public void MapMediaState_OnlyReady_HasEmptyReason()
    {
        foreach (var value in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, -1, 99 })
        {
            var (state, reason) = CdBurnHelpers.MapMediaState(value);
            Assert.AreEqual(state == CdBurnState.Ready, string.IsNullOrEmpty(reason), $"value {value}");
        }
    }
}
