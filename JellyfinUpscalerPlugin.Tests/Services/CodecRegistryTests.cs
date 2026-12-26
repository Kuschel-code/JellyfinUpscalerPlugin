using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// v1.6.1.23 (P0) regression guards for CodecRegistry &lt;-&gt; UI dropdown sync.
    /// </summary>
    /// <remarks>
    /// Background:
    /// Before v1.6.1.23 four code paths each had their own list, and picking AV1, NVENC or QSV in the
    /// dropdown silently fell back to libx264 on save.
    /// </remarks>
    public class CodecRegistryTests
    {
        [Fact]
        public void OutputCodecs_HasExactly10Entries_LockingDriftAgainstUI()
        {
            // Drift-lock: if you add or remove a codec you MUST update both the UI and this count.
            CodecRegistry.OutputCodecs.Should().HaveCount(10,
                "the settings UI #OutputCodec dropdown advertises 10 codecs across 3 optgroups");
        }

        [Theory]
        [InlineData("libx264")]
        [InlineData("libx265")]
        [InlineData("libsvtav1")]
        [InlineData("libvpx-vp9")]
        [InlineData("h264_nvenc")]
        [InlineData("hevc_nvenc")]
        [InlineData("av1_nvenc")]
        [InlineData("h264_qsv")]
        [InlineData("hevc_qsv")]
        [InlineData("av1_qsv")]
        public void OutputCodecs_ContainsEachUIDropdownOption(string codec)
        {
            CodecRegistry.OutputCodecs.Should().Contain(codec,
                "this codec is offered in the #OutputCodec dropdown and must be accepted by Save");
        }

        [Fact]
        public void OutputCodecs_IsCaseInsensitive_SoUIOrUserCannotBreakSaveByCasing()
        {
            CodecRegistry.OutputCodecs.Contains("LIBX264").Should().BeTrue();
            CodecRegistry.OutputCodecs.Contains("H264_NVENC").Should().BeTrue();
        }

        [Fact]
        public void OutputCodecs_OffersNoStreamCopy()
        {
            // The input of the encoder is a folder of upscaled PNG frames. "Copying" that gives an
            // MKV with a PNG video track, which no player shows.
            CodecRegistry.OutputCodecs.Should().NotContain("copy");
        }

        // v1.7.1 - HtmlDropdown_ListsExactlyTheCodecsInRegistry was moved to
        // RegistryDriftLockTests.HtmlDropdown_MatchesRegistry [Theory] for DRY across registries.
    }
}
