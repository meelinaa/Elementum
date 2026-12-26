using System.Net;
using Elementum.Api.Hosting;

namespace Elementum.UnitTests.Api.Hosting;

public class RateLimitKeyTests
{
    // [R]IGHT-BICEP: every IPv4 address has its own limit
    [Fact]
    public void For_WhenIPv4_ReturnsTheAddress()
    {
        Assert.Equal("203.0.113.10", RateLimitKey.For(IPAddress.Parse("203.0.113.10")));
        Assert.NotEqual(
            RateLimitKey.For(IPAddress.Parse("203.0.113.10")),
            RateLimitKey.For(IPAddress.Parse("203.0.113.11")));
    }

    // RIGHT-[B]ICEP: the first 64 bits count, so the last address of a network still belongs to it, but the next does not
    [Theory]
    [InlineData("2001:db8:1:2::", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff:ffff:ffff:ffff", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::", "2001:db8:1:3::/64")]
    [InlineData("fe80::1%3", "fe80::/64")] // The number after % only means something on the own computer
    public void For_WhenIPv6_ReturnsTheNetwork(string address, string expected) =>
        Assert.Equal(expected, RateLimitKey.For(IPAddress.Parse(address)));

    // RIGHT-BIC[E]P: the web server can also report IPv4 addresses like this. As one IPv6 network, all IPv4 clients
    // would share a single limit
    [Fact]
    public void For_WhenIPv4IsWrittenAsIPv6_ReturnsTheIPv4Address() =>
        Assert.Equal("203.0.113.10", RateLimitKey.For(IPAddress.Parse("::ffff:203.0.113.10")));

    // RIGHT-[B]ICEP: without an address, e.g. with a Unix socket, the requests share one limit
    [Fact]
    public void For_WhenAddressIsMissing_ReturnsFixedKey() =>
        Assert.Equal("unknown", RateLimitKey.For(null));
}
