namespace RealEase.Application.Dtos.Contract;

public sealed record ContractBalanceDto(long ContractId, decimal Total, decimal Paid, decimal Outstanding, decimal Overpaid)
{
    public static ContractBalanceDto Calculate(long id, decimal total, decimal paid) =>
        new(id, total, paid, Math.Max(0, total - paid), Math.Max(0, paid - total));
}
