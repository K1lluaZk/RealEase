using RealEase.Application.Dtos.AgentInquiry;
using RealEase.Application.Services;
using RealEase.Domain.Models;
using RealEase.Persistence.Context;
using Xunit;

namespace RealEase.Tests;

public sealed class BusinessRulesTests
{
    [Theory]
    [InlineData("pendiente", VisitStatuses.Pending)]
    [InlineData("cancelada", VisitStatuses.Cancelled)]
    [InlineData("confirmed", VisitStatuses.Confirmed)]
    [InlineData("invalid", null)]
    public void VisitStatusIsNormalized(string status, string? expected) =>
        Assert.Equal(expected, VisitStatuses.Normalize(status));

    [Fact]
    public async Task RentalInquiryRequiresProperty()
    {
        using var db = new RealEaseDbContext();
        var service = new AgentInquiryService(db);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAsync(new AgentInquiryDto { Intent = "rent" }));
    }

    [Fact]
    public async Task SellerInquiryCannotIncludeRentalProperty()
    {
        using var db = new RealEaseDbContext();
        var service = new AgentInquiryService(db);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAsync(new AgentInquiryDto { Intent = "sell", PropertyId = 21 }));
    }

    [Fact]
    public async Task InvalidInquiryStatusIsRejectedBeforeDatabaseAccess()
    {
        using var db = new RealEaseDbContext();
        var service = new AgentInquiryService(db);
        Assert.Equal(InquiryUpdateResult.InvalidStatus, await service.UpdateStatusAsync(1, "invalid", null));
    }
}
