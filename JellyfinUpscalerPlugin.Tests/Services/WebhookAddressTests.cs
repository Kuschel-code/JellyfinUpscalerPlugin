using System.Net;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class WebhookAddressTests
{
    [Theory]
    [InlineData("fd00::1", true)]
    [InlineData("fc12:3456::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:192.168.1.1", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("2606:4700::1111", false)]
    [InlineData("93.184.216.34", false)]
    public void Private_ranges_are_recognised_in_both_families(string address, bool blocked)
        => Assert.Equal(blocked, UpscalerCore.IsPrivateOrReservedIp(IPAddress.Parse(address)));
}
