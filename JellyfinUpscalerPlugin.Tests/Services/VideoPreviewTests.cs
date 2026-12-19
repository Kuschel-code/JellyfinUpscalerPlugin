using System.Text.Json;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

public class VideoPreviewTests
{
    [Theory]
    [InlineData("[]", false)]
    [InlineData("[{}]", true)]
    [InlineData("[{\"color_transfer\":\"bt709\"}]", true)]
    [InlineData("[{}, {\"color_transfer\":\"smpte2084\"}]", false)]
    [InlineData("[{\"color_transfer\":\"arib-std-b67\"}]", false)]
    [InlineData("[{\"color_primaries\":\"bt2020\"}]", false)]
    [InlineData("[{\"side_data_list\":[{\"side_data_type\":\"Mastering display metadata\"}]}]", false)]
    [InlineData("[{\"side_data_list\":[{\"side_data_type\":\"DOVI configuration record\"}]}]", false)]
    public void ChecksDecodedFramesEvenWhenStreamIsUntagged(string frames, bool allowed)
    {
        using var probe = JsonDocument.Parse("{\"streams\":[{}],\"frames\":" + frames + "}");
        Assert.Equal(allowed, VideoPreview.IsSdr(probe.RootElement));
    }

    [Fact]
    public void StreamHdrCannotBeOverriddenByUntaggedFrames()
    {
        using var probe = JsonDocument.Parse("""{"streams":[{"color_transfer":"smpte2084"}],"frames":[{}]}""");
        Assert.False(VideoPreview.IsSdr(probe.RootElement));
    }
}
