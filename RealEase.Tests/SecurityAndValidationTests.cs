using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Dtos.User;
using RealEase.Application.Dtos.Visit;
using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using RealEase.Web.Controllers;
using RealEase.Web.Models;
using RealEase.Web.Services;
using Xunit;

namespace RealEase.Tests;

public sealed class SecurityAndValidationTests
{
    [Fact]
    public async Task LoginShowsRateLimitMessageOnTooManyRequests()
    {
        using var client = new HttpClient(new StubHandler(HttpStatusCode.TooManyRequests))
        {
            BaseAddress = new Uri("https://localhost/")
        };
        var controller = new AccountController(new RealEaseApiClient(client), NullLogger<AccountController>.Instance);

        var result = await controller.Login(new LoginViewModel { Email = "test@example.com", Password = "secret" }, default);

        Assert.IsType<ViewResult>(result);
        Assert.Contains(
            controller.ModelState.Values.SelectMany(value => value.Errors),
            error => error.ErrorMessage.Contains("Demasiados intentos"));
    }

    [Fact]
    public async Task UsersControllerEditNormalizesStoredRoleFromApi()
    {
        var userId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new UserDto
        {
            Id = userId,
            FirstName = "Ana",
            LastName = "Perez",
            Email = "ana@example.com",
            Role = "host",
            IsActive = true
        });
        using var client = new HttpClient(new StubHandler(HttpStatusCode.OK, payload))
        {
            BaseAddress = new Uri("https://localhost/")
        };
        var controller = new UsersController(new RealEaseApiClient(client), NullLogger<UsersController>.Instance);

        var result = await controller.Edit(userId, default);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<User>(view.Model);
        Assert.Equal(userId, model.Id);
        Assert.Equal(UserRoles.Agent, model.Role);
    }

    [Fact]
    public async Task UsersControllerDetailsReturnsNotFoundWhenApiReturns404()
    {
        using var client = new HttpClient(new StubHandler(HttpStatusCode.NotFound))
        {
            BaseAddress = new Uri("https://localhost/")
        };
        var controller = new UsersController(new RealEaseApiClient(client), NullLogger<UsersController>.Instance);

        var result = await controller.Details(Guid.NewGuid(), default);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public void UserDtoRejectsInvalidEmailAndEmptyRequiredFields()
    {
        var dto = new UserDto { FirstName = "", LastName = "", Email = "not-an-email", Role = "" };
        var errors = Validate(dto);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(UserDto.FirstName)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(UserDto.LastName)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(UserDto.Email)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(UserDto.Role)));
    }

    [Fact]
    public void ContractDtoRejectsZeroAmountAndInvalidPropertyId()
    {
        var dto = new ContractDto { PropertyId = 0, TotalAmount = 0m };
        var errors = Validate(dto);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(ContractDto.PropertyId)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(ContractDto.TotalAmount)));
    }

    [Fact]
    public void PaymentDtoRejectsNegativeAmountAndMissingMethod()
    {
        var dto = new PaymentDto { Amount = -10m, PaymentMethod = "" };
        var errors = Validate(dto);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(PaymentDto.Amount)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(PaymentDto.PaymentMethod)));
    }

    [Fact]
    public void VisitDtoRejectsInvalidPropertyIdAndExcessiveNotes()
    {
        var dto = new VisitDto { PropertyId = 0, Notes = new string('a', 1001) };
        var errors = Validate(dto);
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(VisitDto.PropertyId)));
        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(VisitDto.Notes)));
    }

    [Fact]
    public void ValidDtosPassValidation()
    {
        Assert.Empty(Validate(new UserDto
        {
            Id = Guid.NewGuid(),
            FirstName = "Mario",
            LastName = "Suero",
            Email = "mario@example.com",
            Role = UserRoles.Admin,
            IsActive = true
        }));
        Assert.Empty(Validate(new ContractDto { PropertyId = 1, TotalAmount = 1500m, Status = "pending" }));
        Assert.Empty(Validate(new PaymentDto { Amount = 500m, PaymentMethod = "Transferencia", Status = "pending" }));
        Assert.Empty(Validate(new VisitDto { PropertyId = 1, Notes = "Visita por la tarde" }));
    }

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private sealed class StubHandler(HttpStatusCode statusCode, string? jsonBody = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(statusCode);
            if (jsonBody is not null)
                response.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            return Task.FromResult(response);
        }
    }
}
