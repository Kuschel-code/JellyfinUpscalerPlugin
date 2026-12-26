using FluentAssertions;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>The automatic choice must always end at a model the service can load.</summary>
    [Collection(UpscalerCoreStaticCollection.Name)]
    public class UpscalerCoreAutoModelTests
    {
        private readonly UpscalerCore _core;

        public UpscalerCoreAutoModelTests()
        {
            // ResolveModelForVideo is pure heuristic — none of the injected dependencies
            // are touched in that codepath, so we pass minimal mocks.
            var logger = new Mock<ILogger<UpscalerCore>>().Object;

            // HttpUpscalerService is injected but never called by ResolveModelForVideo.
            var httpLogger = new Mock<ILogger<HttpUpscalerService>>().Object;
            var httpFactory = new Mock<System.Net.Http.IHttpClientFactory>().Object;
            var httpUpscaler = new HttpUpscalerService(httpLogger, httpFactory);

            _core = new UpscalerCore(logger, httpUpscaler);
        }

        [Fact]
        public void EveryAutomaticChoiceIsAModelOfTheCatalog()
        {
            try
            {
                foreach (var tier in new[] { "weak-cpu", "strong-cpu", "strong-gpu", null })
                foreach (var genre in new[] { "Anime", "Drama" })
                foreach (var width in new[] { 0, 320, 640, 1280, 1920, 3840 })
                foreach (var isBatch in new[] { true, false })
                {
                    UpscalerCore.UpdateHardwareTier(tier);
                    var model = _core.ResolveModelForVideoDetailed(new[] { genre }, width, width * 9 / 16, isBatch, forceAuto: true).Model;
                    ModelAvailability.CategoryOf(model).Should().NotBeNull($"'{model}' was chosen for {genre}, {width}, {tier}");
                    ModelAvailability.IsUsableUpscaler(model).Should().BeTrue();
                }
            }
            finally
            {
                UpscalerCore.UpdateHardwareTier(null);
            }
        }

        // Everything else runs on the CPU of a Vulkan service while its graphics card has nothing to do.
        [Fact]
        public void AVulkanServiceGetsAModelForItsGraphicsCard()
        {
            try
            {
                UpscalerCore.ReadHardware("""{"tier":"weak-cpu","recommended_model":"ncnn-animevideo-x2"}""");
                var pick = _core.ResolveModelForVideoDetailed(new[] { "Drama" }, 1280, 720, forceAuto: true);
                pick.Model.Should().Be("ncnn-animevideo-x2");
                pick.Reason.Should().Contain("Vulkan");

                UpscalerCore.ReadHardware("""{"tier":"weak-cpu","recommended_model":"fsrcnn-x2"}""");
                _core.ResolveModelForVideoDetailed(new[] { "Drama" }, 1280, 720, forceAuto: true).Model.Should().NotStartWith("ncnn-");
                UpscalerCore.HardwareTier.Should().Be("weak-cpu");
                foreach (var broken in new[] { "", "no json", "[]", "{}" }) UpscalerCore.ReadHardware(broken);
                UpscalerCore.HardwareTier.Should().Be("weak-cpu", "an answer without a level says nothing new");
            }
            finally
            {
                UpscalerCore.UpdateHardwareTier(null);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnimeGetsAnAnimeModel(bool isBatch)
        {
            _core.ResolveModelForVideoDetailed(new[] { "Animation" }, 1920, 1080, isBatch, forceAuto: true).Model
                .Should().BeOneOf("anime-compact-x4", "realesrgan-animevideo-x4", "apisr-anime-x2", "span-x2");
        }
    }
}
