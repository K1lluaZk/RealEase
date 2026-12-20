using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.Web.Controllers;
using RealEase.Web.Services;
using Xunit;

namespace RealEase.Tests;

public sealed class ContractSessionTests
{
    [Fact]
    public async Task CreateRedirectsToLoginWhenApiRejectsSession()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        using var client = new HttpClient(new UnauthorizedHandler()) { BaseAddress = new Uri("https://localhost/") };
        var controller = new ContractsController(new RealEaseApiClient(client, new ClientFactory(client)), NullLogger<ContractsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
        controller.Url = new TestUrlHelper(new ActionContext(context, new RouteData(), new ActionDescriptor()));

        var result = Assert.IsType<RedirectToActionResult>(await controller.Create(default));

        Assert.Equal("Login", result.ActionName);
        Assert.Equal("Account", result.ControllerName);
        Assert.Equal("/Contracts/Create", result.RouteValues!["returnUrl"]);
        Assert.Contains(".AspNetCore.Cookies", context.Response.Headers.SetCookie.ToString());
    }

    private sealed class TestUrlHelper(ActionContext context) : IUrlHelper
    {
        public ActionContext ActionContext => context;
        public string? Action(UrlActionContext actionContext) => "/Contracts/Create";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => true;
        public string? Link(string? routeName, object? values) => null;
        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class UnauthorizedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
    }
}
