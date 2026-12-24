using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Controllers;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services;

/// <summary>
/// The service answers /health without a token, so "Test Connection" was green while every
/// upscale was refused. The README even showed a start command without a token.
/// </summary>
public sealed class ServiceTokenTests : IDisposable
{
    private readonly MockHttpMessageHandler _http = new();
    private readonly HttpClient _client;
    private readonly HttpUpscalerService _ai;

    public ServiceTokenTests()
    {
        _client = _http.ToHttpClient();
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(_client);
        _ai = new HttpUpscalerService(NullLogger<HttpUpscalerService>.Instance, factory.Object);
        _http.When("*/health").Respond("application/json", "{}");
        _http.When("*/status").Respond("application/json", """{"current_model":"span-x2"}""");
    }

    public void Dispose()
    {
        _ai.Dispose();
        _client.Dispose();
        _http.Dispose();
    }

    private async Task<JsonElement> Health()
    {
        using var hardware = new HardwareBenchmarkService(NullLogger<HardwareBenchmarkService>.Instance, new Mock<IApplicationPaths>().Object, _ai);
        var controller = new UpscalerController(NullLogger<UpscalerController>.Instance,
            null!, null!, null!, null!, hardware, null!, null!, null!, null!, null!, null!);
        var answer = Assert.IsType<OkObjectResult>((await controller.CheckServiceHealth()).Result);
        return JsonDocument.Parse(JsonSerializer.Serialize(answer.Value)).RootElement;
    }

    [Theory]
    [InlineData("API_TOKEN not configured. Set API_TOKEN env var or create a managed token to secure this service.", "unset")]
    [InlineData("Invalid or missing API token", "missing")] // no token is configured in the plugin either
    public async Task A_reachable_service_that_refuses_the_token_is_not_ready(string detail, string expected)
    {
        _http.When("*/auth/tokens").Respond(HttpStatusCode.Forbidden, "application/json", JsonSerializer.Serialize(new { detail }));

        var health = await Health();

        Assert.True(health.GetProperty("available").GetBoolean());
        Assert.Equal(expected, health.GetProperty("tokenState").GetString());
    }

    [Fact]
    public void A_token_that_does_not_match_is_told_apart_from_a_missing_one()
    {
        Assert.Equal("wrong", HttpUpscalerService.DescribeTokenRefusal("Invalid or missing API token", "abc"));
        Assert.Equal("missing", HttpUpscalerService.DescribeTokenRefusal("Invalid or missing API token", " "));
    }

    [Fact]
    public async Task An_accepted_token_is_ok()
    {
        _http.When("*/auth/tokens").Respond("application/json", """{"tokens":[]}""");
        Assert.Equal("ok", (await Health()).GetProperty("tokenState").GetString());
    }

    [Fact]
    public async Task An_older_service_without_the_endpoint_is_not_called_refused()
    {
        _http.When("*/auth/tokens").Respond(HttpStatusCode.NotFound);
        Assert.Equal(JsonValueKind.Null, (await Health()).GetProperty("tokenState").ValueKind);
    }

    [Fact]
    public async Task The_token_is_not_checked_again_on_every_poll()
    {
        var checks = 0;
        _http.When("*/auth/tokens").Respond(_ => { checks++; return new HttpResponseMessage(HttpStatusCode.OK); });

        await Health();
        await Health();
        Assert.Equal(1, checks);
    }
}
