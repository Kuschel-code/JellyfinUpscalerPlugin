using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>What the plugin asks the AI service for, and what it makes of the answer.</summary>
public sealed class AiAnswerTests
{
    private static byte[] ImageBytes()
    {
        using var image = new Image<Rgb24>(2, 2);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    [Fact]
    public async Task ARefusedImageHasNoPictureOnlyTheReason()
    {
        using var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("http://localhost:5000/status")
            .Respond("application/json", "{\"current_model\":\"realesrgan-x4\"}");
        mockHttp.When("http://localhost:5000/upscale")
            .Respond(HttpStatusCode.Unauthorized, "application/json", "{\"detail\":\"API key required\"}");
        using var client = mockHttp.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(client);
        using var service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object);
        var core = new UpscalerCore(NullLogger<UpscalerCore>.Instance, service);

        var result = await core.UpscaleImageAsync(ImageBytes(), "realesrgan-x4", 2, CancellationToken.None);

        Assert.False(result.UsedAi);
        Assert.Contains("401", result.Error);
        Assert.Contains("API key required", result.Error);
        Assert.Empty(result.Data);
    }

    // Posters stay PNG, which keeps their transparency. Frames of a film come back unpacked.
    [Theory]
    [InlineData(true, "image/bmp, image/png")]
    [InlineData(false, "")]
    public async Task Only_film_frames_are_asked_for_unpacked_and_stay_out_of_the_log(bool unpacked, string accept)
    {
        var asked = "?";
        using var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*/status").Respond("application/json", "{\"current_model\":\"realesrgan-x4\"}");
        mockHttp.When("*/upscale").Respond(request =>
        {
            asked = request.Headers.Accept.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) };
        });
        using var client = mockHttp.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(client);
        using var service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object);

        var log = new Mock<ILogger<UpscalerCore>>();

        await new UpscalerCore(log.Object, service)
            .UpscaleImageAsync(ImageBytes(), "realesrgan-x4", 2, CancellationToken.None, unpacked);

        Assert.Equal(accept, asked);
        // A film has more than a hundred thousand frames.
        log.Verify(l => l.Log(LogLevel.Information, It.IsAny<EventId>(), It.Is<It.IsAnyType>((v, _) => v.ToString()!.StartsWith("Image upscaled")),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Exactly(unpacked ? 0 : 1));
    }

    // The switch for faces was saved and shown, and no film ever went through a face model.
    [Theory]
    [InlineData(true, true, "codeformer")]
    [InlineData(true, false, null)]   // a poster
    [InlineData(false, true, null)]
    public async Task Film_frames_name_the_face_model_when_the_switch_is_on(bool on, bool film, string? expected)
    {
        var form = "";
        using var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*/upscale").Respond(async request =>
        {
            form = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1 }) };
        });
        using var client = mockHttp.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(client);
        using var service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object)
        {
            Settings = () => new PluginConfiguration { EnableFaceRestore = on, FaceRestoreModel = "codeformer" }
        };

        await service.UpscaleImageAsync(ImageBytes(), 2, unpacked: film);

        Assert.Equal(expected != null, form.Contains("name=faces"));
        if (expected != null) Assert.Contains(expected, form);
    }

    // The first frame used to wait for the 340 MB of the face model, and a slow line took longer than
    // the two minutes a frame may take: the first film failed.
    [Theory]
    [InlineData(true, "gfpgan-v1.4")]
    [InlineData(false, null)]
    public async Task The_face_model_is_downloaded_before_the_first_frame_with_the_patient_client(bool on, string? expected)
    {
        var form = "";
        using var mockHttp = new MockHttpMessageHandler();
        mockHttp.When("*/models/download").Respond(async request =>
        {
            form = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = mockHttp.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("AiUpscalerDownload")).Returns(client);
        using var service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object)
        {
            Settings = () => new PluginConfiguration { EnableFaceRestore = on, FaceRestoreModel = "gfpgan-v1.4" }
        };

        Assert.Null(await service.PrepareFaceModelAsync(CancellationToken.None));

        Assert.Equal(expected != null, form.Contains("gfpgan-v1.4"));
    }

    [Fact]
    public async Task CancelledCoreRequestNeverProducesFallbackBytes()
    {
        using var service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance,
            new Mock<IHttpClientFactory>(MockBehavior.Strict).Object);
        var core = new UpscalerCore(NullLogger<UpscalerCore>.Instance, service);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => core.UpscaleImageAsync(
            ImageBytes(), "realesrgan-x4", 2, cancelled.Token));
    }
}
