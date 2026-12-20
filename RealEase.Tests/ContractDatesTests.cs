using RealEase.Application.Dtos.Contract;
using RealEase.Application.Services;
using Xunit;

namespace RealEase.Tests;

public sealed class ContractDatesTests
{
    [Fact]
    public void CreateStoresUtcDatesAndCreationTime()
    {
        var start = new DateTime(2026, 12, 21);
        var end = new DateTime(2027, 12, 21);
        var created = new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);
        var dto = new ContractDto { StartDate = start, EndDate = end, TotalAmount = 45000 };

        var contract = ContractService.CreateEntity(dto, created);

        Assert.Equal(start.Ticks, contract.StartDate.Ticks);
        Assert.Equal(end.Ticks, contract.EndDate.Ticks);
        Assert.Equal(DateTimeKind.Utc, contract.StartDate.Kind);
        Assert.Equal(DateTimeKind.Utc, contract.EndDate.Kind);
        Assert.Equal(created, contract.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, contract.CreatedAt.Kind);
    }
}
