using System;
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
}
