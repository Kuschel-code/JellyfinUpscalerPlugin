using FluentAssertions;
using JellyfinUpscalerPlugin.Services;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>Which model ids a job may use, and what happens to the others.</summary>
    public class ModelAvailabilityTests
    {
        [Theory]
        [InlineData("realesrgan-x4")]
        [InlineData("nomos2-realplksr-x4")]
        [InlineData("my-custom-upscaler")] // imports are not in the bundled catalog
        public void UpscalersAreKept(string model)
        {
            ModelAvailability.IsUsableUpscaler(model).Should().BeTrue();
            ModelAvailability.PickAvailable(model, "fsrcnn-x2").Should().Be(model);
        }

        // Settings saved by an older version can still name a model that left the catalog.
        [Theory]
        [InlineData("edvr-m-x4")]
        [InlineData("Animesr-V2-X4")]
        [InlineData("real-cugan-x4")]
        [InlineData("rife-v4.9")]
        // These two belong to other functions.
        [InlineData("tiny-yolov3")]
        [InlineData("gfpgan-v1.4")]
        [InlineData("")]
        [InlineData("  ")]
        public void EverythingElseIsReplaced(string model)
        {
            ModelAvailability.IsUsableUpscaler(model).Should().BeFalse();
            ModelAvailability.PickAvailable(model, null!, " ", "drct-l-x4", "fsrcnn-x2").Should().Be("fsrcnn-x2");
            ModelAvailability.PickAvailable(model, "cain").Should().Be("realesrgan-x4");
            ModelAvailability.Chain(model, "drct-l-x4, fsrcnn-x2,FSRCNN-X2,span-x2").Should().Equal("fsrcnn-x2", "span-x2");
            ModelAvailability.Chain(model, "cain").Should().Equal("realesrgan-x4");
        }

        [Fact]
        public void TheLastResortIsInTheCatalog() =>
            ModelAvailability.CategoryOf("realesrgan-x4").Should().Be("realesrgan");
        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData("auto", true)]
        [InlineData("edvr-m-x4", true)]
        [InlineData("tiny-yolov3", true)]
        [InlineData("fsrcnn-x2", false)]
        [InlineData("omdb-my-import", false)]
        public void A_saved_model_that_left_the_catalog_hands_over_to_automatic_mode(string? saved, bool auto) =>
            ModelAvailability.IsAuto(saved).Should().Be(auto);
    }
}
