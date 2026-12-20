using RealEase.Domain.Models;
using RealEase.Application.Dtos.Contract;
using Xunit;

namespace RealEase.Tests;

public sealed class BusinessLifecycleTests
{
    [Theory]
    [InlineData("Pending", "signed", true)]
    [InlineData("signed", "active", true)]
    [InlineData("active", "cancelled", true)]
    [InlineData("active", "pending", false)]
    [InlineData("cancelled", "active", false)]
    [InlineData("pending", "unknown", false)]
    public void ContractTransitionsAreRestricted(string current, string next, bool expected) =>
        Assert.Equal(expected, ContractStatuses.CanTransition(current, next));

    [Theory]
    [InlineData("pending", "completed", true)]
    [InlineData("completed", "refunded", true)]
    [InlineData("pending", "refunded", false)]
    [InlineData("failed", "completed", false)]
    [InlineData("refunded", "completed", false)]
    public void PaymentTransitionsAreRestricted(string current, string next, bool expected) =>
        Assert.Equal(expected, PaymentStatuses.CanTransition(current, next));

    [Theory]
    [InlineData("pendiente", "confirmed", true)]
    [InlineData("confirmed", "completed", true)]
    [InlineData("pending", "completed", false)]
    [InlineData("cancelled", "confirmed", false)]
    public void VisitTransitionsAreRestricted(string current, string next, bool expected) =>
        Assert.Equal(expected, VisitStatuses.CanTransition(current, next));

    [Theory]
    [InlineData("pending", "contacted", true)]
    [InlineData("contacted", "scheduled", true)]
    [InlineData("pending", "scheduled", false)]
    [InlineData("closed", "contacted", false)]
    public void InquiryTransitionsAreRestricted(string current, string next, bool expected) =>
        Assert.Equal(expected, InquiryStatuses.CanTransition(current, next));

    [Theory]
    [InlineData("Disponible", true)]
    [InlineData("active", true)]
    [InlineData("Mantenimiento", false)]
    [InlineData("Ocupado", false)]
    [InlineData("unknown", false)]
    [InlineData(null, true)]
    public void OnlyAvailablePropertiesArePublic(string? status, bool expected) =>
        Assert.Equal(expected, PropertyStatuses.IsPublic(status));

    [Fact]
    public void ContractPeriodsCanTouchWithoutOverlapping()
    {
        var start = new DateTime(2027, 1, 1);
        var end = start.AddDays(10);
        Assert.False(ContractStatuses.Overlaps(start, end, end, end.AddDays(1)));
        Assert.True(ContractStatuses.Overlaps(start, end, end.AddDays(-1), end.AddDays(1)));
    }

    [Theory]
    [InlineData(100, 40, 60, 0)]
    [InlineData(100, 100, 0, 0)]
    [InlineData(100, 120, 0, 20)]
    public void BalanceReportsOutstandingAndExistingOverpayments(decimal total, decimal paid, decimal outstanding, decimal overpaid)
    {
        var balance = ContractBalanceDto.Calculate(1, total, paid);
        Assert.Equal(outstanding, balance.Outstanding);
        Assert.Equal(overpaid, balance.Overpaid);
    }
}
