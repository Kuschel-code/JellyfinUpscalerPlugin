using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Controllers;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.IO;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>
/// "Test Upscale" said "Upscale OK" with a wrong token, an unknown model and no service at all:
/// the endpoint answered every failure with a locally resized picture and HTTP 200.
/// </summary>
public sealed class ImageUpscaleEndpointTests : IDisposable
{
    private readonly MockHttpMessageHandler _http = new();
    private HttpClient? _client;
    private HttpUpscalerService? _service;
    private UpscalerCore? _core;

    public void Dispose()
    {
        _core?.Dispose();
        _service?.Dispose();
        _client?.Dispose();
        _http.Dispose();
    }

    private UpscalerController Controller()
    {
        _client = _http.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(_client);
        _service = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object)
        {
            DelayAsync = (_, _) => Task.CompletedTask
        };
        _core = new UpscalerCore(NullLogger<UpscalerCore>.Instance, new Mock<IMediaEncoder>().Object,
            new Mock<IFileSystem>().Object, new Mock<IApplicationPaths>().Object, _service);
        var controller = new UpscalerController(NullLogger<UpscalerController>.Instance,
            null!, null!, null!, null!, null!, _core, null!, null!, null!, factory.Object, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    // The limiter counts per user; a fresh one keeps the tests independent.
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        new[] { new Claim(ClaimTypes.Name, Guid.NewGuid().ToString()) }, "test"))
                }
            }
        };
        controller.Request.Body = new MemoryStream(new byte[] { 1, 2, 3 });
        return controller;
    }

    private static string Text(ObjectResult result) => JsonSerializer.Serialize(result.Value);

    [Fact]
    public async Task A_refused_token_is_reported_with_the_words_of_the_service()
    {
        _http.When("*/status").Respond("application/json", "{}");
        _http.When("*/models/*").Respond(HttpStatusCode.Forbidden, "application/json",
            """{"detail":"Invalid or missing API token"}""");

        var result = Assert.IsType<ObjectResult>(await Controller().UpscaleImage("fsrcnn-x2", 2));

        Assert.Equal(502, result.StatusCode);
        Assert.Contains("Invalid or missing API token", Text(result));
    }

    [Fact]
    public async Task A_missing_service_is_an_error_and_not_a_resized_picture()
    {
        _http.When("*").Throw(new HttpRequestException("Connection refused"));

        var result = Assert.IsType<ObjectResult>(await Controller().UpscaleImage("fsrcnn-x2", 2));

        Assert.Equal(502, result.StatusCode);
        Assert.Contains("Connection refused", Text(result));
    }

    [Fact]
    public async Task A_picture_from_the_service_names_the_model_that_made_it()
    {
        _http.When("*/status").Respond("application/json", """{"current_model":"fsrcnn-x2"}""");
        _http.When("*/upscale").Respond("image/png", new MemoryStream(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1 }));
        var controller = Controller();

        var result = Assert.IsType<FileContentResult>(await controller.UpscaleImage("fsrcnn-x2", 2));

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal("fsrcnn-x2", controller.Response.Headers["X-Upscaler-Model"].ToString());
    }

    [Fact]
    public void Errors_of_the_endpoint_can_be_written_as_json()
    {
        // [Produces("application/octet-stream")] turned every JSON error into an empty 406.
        var produces = typeof(UpscalerController).GetMethod(nameof(UpscalerController.UpscaleImage))!
            .GetCustomAttributes(typeof(ProducesAttribute), true).Cast<ProducesAttribute>().ToList();

        Assert.True(produces.Count == 0 || produces.All(p => p.ContentTypes.Contains("application/json")));
    }
}
