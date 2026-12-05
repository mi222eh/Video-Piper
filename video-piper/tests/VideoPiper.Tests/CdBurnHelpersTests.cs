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

    // ── Red Book (audio CD) geometry (#44) ───────────────────────────────────

    [TestMethod]
    public void MsfToLba_KnownAddresses()
    {
        // LBA 0 is 00:00:00 (the first user sector; the CD +150 offset is presentation-only).
        Assert.AreEqual(0, CdBurnHelpers.MsfToLba(0, 0, 0));
        // 01:00:00 = 60s × 75 = 4500 frames.
        Assert.AreEqual(4500, CdBurnHelpers.MsfToLba(1, 0, 0));
        // 00:00:01 = 75 frames.
        Assert.AreEqual(75, CdBurnHelpers.MsfToLba(0, 1, 0));
    }

    [TestMethod]
    public void MsfToLba_Negative_ReturnsMinusOne()
    {
        Assert.AreEqual(-1, CdBurnHelpers.MsfToLba(-1, 0, 0));
        Assert.AreEqual(-1, CdBurnHelpers.MsfToLba(0, -1, 0));
        Assert.AreEqual(-1, CdBurnHelpers.MsfToLba(0, 0, -1));
    }

    [TestMethod]
    public void LbaToMsf_RoundTrips_MsfToLba()
    {
        foreach (var (m, s, f) in new[] { (0, 0, 0), (1, 0, 0), (3, 30, 37), (10, 5, 74) })
        {
            var lba = CdBurnHelpers.MsfToLba(m, s, f);
            var (rm, rs, rf) = CdBurnHelpers.LbaToMsf(lba);
            Assert.AreEqual(m, rm, $"minute for {m}:{s}:{f}");
            Assert.AreEqual(s, rs, $"second for {m}:{s}:{f}");
            Assert.AreEqual(f, rf, $"frame for {m}:{s}:{f}");
        }
    }

    [TestMethod]
    public void LbaToMsf_Negative_ClampsToZero()
    {
        var (m, s, f) = CdBurnHelpers.LbaToMsf(-100);
        Assert.AreEqual(0, m);
        Assert.AreEqual(0, s);
        Assert.AreEqual(0, f);
    }

    [TestMethod]
    public void FormatCdTime_KnownValues()
    {
        // LBA 0 → 00:00:00 → "00:00"
        Assert.AreEqual("00:00", CdBurnHelpers.FormatCdTime(0));
        // LBA 4500 → 60s → "01:00"
        Assert.AreEqual("01:00", CdBurnHelpers.FormatCdTime(4500));
    }

    [TestMethod]
    public void ComputeTrackLayout_GaplessStartsAtZero()
    {
        var frames = new[] { 75, 150, 300 };
        var total = CdBurnHelpers.ComputeTrackLayout(frames, out var starts, out var ends);
        Assert.AreEqual(525, total);
        CollectionAssert.AreEqual(new[] { 0, 75, 225 }, starts.ToList());
        CollectionAssert.AreEqual(new[] { 75, 225, 525 }, ends.ToList());
    }

    [TestMethod]
    public void ComputeTrackLayout_Empty_IsZero()
    {
        var total = CdBurnHelpers.ComputeTrackLayout(Array.Empty<int>(), out var starts, out var ends);
        Assert.AreEqual(0, total);
        Assert.AreEqual(0, starts.Count);
        Assert.AreEqual(0, ends.Count);
    }

    [TestMethod]
    public void AudioFitsOnMedia_Boundary()
    {
        var frames = new[] { 100, 100 };
        Assert.IsTrue(CdBurnHelpers.AudioFitsOnMedia(frames, 200));
        Assert.IsFalse(CdBurnHelpers.AudioFitsOnMedia(frames, 199));
        Assert.IsTrue(CdBurnHelpers.AudioFitsOnMedia(Array.Empty<int>(), 0));
    }

    [TestMethod]
    public void TrackProgress_ClampsAndFields()
    {
        var p = CdBurnHelpers.TrackProgress(2, 5, "Låt 3.mp3", 150.0, "Skriver…");
        Assert.AreEqual(2, p.CompletedFiles);
        Assert.AreEqual(5, p.TotalFiles);
        Assert.AreEqual("Låt 3.mp3", p.CurrentFile);
        Assert.AreEqual(100.0, p.Percent); // clamped
        Assert.AreEqual("Skriver…", p.Phase);

        var q = CdBurnHelpers.TrackProgress(-1, 5, "x", -5.0, "Förbereder…");
        Assert.AreEqual(0, q.CompletedFiles); // clamped to 0
        Assert.AreEqual(0.0, q.Percent);      // clamped to 0
    }
}
