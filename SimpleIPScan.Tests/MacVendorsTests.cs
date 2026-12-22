using System.Net.NetworkInformation;
using SimpleIPScan.Core;

namespace SimpleIPScan.Tests;

public class MacVendorsTests
{
    [Theory]
    [InlineData("00-00-00-12-34-56", "XEROX CORPORATION")]
    [InlineData("00-55-DA-01-23-45", "Shinko Technos co.,ltd.")] // Subdivided prefix
    [InlineData("00-55-DA-11-23-45", "KoolPOS Inc.")]
    [InlineData("DA-A1-19-12-34-56", MacVendors.PrivateAddress)]
    public void Finds_the_manufacturer(string mac, string expected) =>
        Assert.Equal(expected, MacVendors.Find(PhysicalAddress.Parse(mac)));

    [Fact]
    public void Formats_with_colons() =>
        Assert.Equal("0A:1B:2C:3D:4E:5F", MacVendors.Format(PhysicalAddress.Parse("0A-1B-2C-3D-4E-5F")));
}
