using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RealEase.Domain.Models;
using RealEase.Persistence.Context;
using RealEase.Web.Controllers;
using RealEase.Web.Models;
using RealEase.Web.Services;
using Xunit;

namespace RealEase.Tests;

public sealed class AccessTests
{
    [Theory]
    [InlineData("host", UserRoles.Agent)]
    [InlineData("guest", UserRoles.Client)]
    [InlineData("administrator", UserRoles.Admin)]
    [InlineData("unknown", null)]
    public void NormalizesStoredRoles(string role, string? expected) =>
        Assert.Equal(expected, UserRoles.Normalize(role));

    [Fact]
    public void DatabasePortOverridePreservesOtherSettings()
    {
        var result = new NpgsqlConnectionStringBuilder(DatabaseConnection.Configure(
            "Host=localhost;Port=5432;Database=test;Username=test", 6543));
        Assert.Equal(6543, result.Port);
        Assert.Equal("test", result.Database);
    }

    [Fact]
    public void DatabasePortRejectsInvalidValues() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DatabaseConnection.Configure("Host=localhost", 70000));

    [Fact]
    public async Task LoginShowsRetryMessageOnTimeout()
    {
        using var client = new HttpClient(new TimeoutHandler()) { BaseAddress = new Uri("https://localhost/") };
        var controller = new AccountController(new RealEaseApiClient(client), NullLogger<AccountController>.Instance);
        var result = await controller.Login(new LoginViewModel { Email = "test@example.com", Password = "test" }, default);
        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
    }

    [Fact]
    public async Task LoginShowsInvalidCredentialsOnUnauthorized()
    {
        using var client = new HttpClient(new UnauthorizedHandler()) { BaseAddress = new Uri("https://localhost/") };
        var controller = new AccountController(new RealEaseApiClient(client), NullLogger<AccountController>.Instance);
        var result = await controller.Login(new LoginViewModel { Email = "test@example.com", Password = "test" }, default);
        Assert.IsType<ViewResult>(result);
        Assert.Contains(controller.ModelState.Values.SelectMany(value => value.Errors),
            error => error.ErrorMessage.Contains("Correo o contraseña incorrectos"));
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("Timeout"));
    }

    private sealed class UnauthorizedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
    }
}
