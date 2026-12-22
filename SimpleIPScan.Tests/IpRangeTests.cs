using SimpleIPScan.Core;

namespace SimpleIPScan.Tests;

public class IpRangeTests
{
    private static IpRange Create(string start, string end)
    {
        Assert.True(IpRange.TryCreate(start, end, out var range, out var error), error);
        return range!;
    }

    [Fact]
    public void Covers_every_address_when_the_second_octet_changes()
    {
        var range = Create("10.0.255.254", "10.1.0.1");

        Assert.Equal(4, range.Count);
        Assert.Equal(
            ["10.0.255.254", "10.0.255.255", "10.1.0.0", "10.1.0.1"],
            range.Addresses().Select(address => address.ToString()));
    }

    [Fact]
    public void Handles_the_last_possible_address()
    {
        var range = Create("255.255.255.255", "255.255.255.255");
        Assert.Equal("255.255.255.255", Assert.Single(range.Addresses()).ToString());
    }

    [Fact]
    public void Reads_leading_zeros_as_decimal() =>
        Assert.Equal("192.168.1.10", Create("192.168.001.010", "192.168.1.20").Start.ToString());

    [Theory]
    [InlineData("", "192.168.1.1", "start")]
    [InlineData(null, "192.168.1.1", "start")]
    [InlineData("10.1", "192.168.1.1", "start")]
    [InlineData("::1", "192.168.1.1", "start")]
    [InlineData("192.168.1.1", "192.168.1.256", "end address is not valid")]
    [InlineData("192.168.1.1", "192.168.1.-1", "end address is not valid")]
    [InlineData("192.168.1.2", "192.168.1.1", "lower than")]
    [InlineData("0.0.0.0", "255.255.255.255", "too large")]
    [InlineData("10.0.0.0", "10.1.0.0", "too large")]
    public void Rejects_bad_ranges(string? start, string? end, string expected)
    {
        Assert.False(IpRange.TryCreate(start, end, out _, out var error));
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Allows_the_largest_range() =>
        Assert.Equal(IpRange.MaxAddresses, Create("10.0.0.0", "10.0.255.255").Count);
}
