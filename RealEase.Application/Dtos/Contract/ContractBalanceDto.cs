namespace RealEase.Application.Dtos.Contract;

public sealed record ContractBalanceDto(
    long ContractId,
    decimal Total,
    decimal Paid,
    decimal Outstanding,
    decimal Overpaid,
    decimal Pending = 0m)
{
    public decimal AvailableToPay => Math.Max(0, Total - Paid - Pending);

    public static ContractBalanceDto Calculate(long id, decimal total, decimal paid, decimal pending = 0m) =>
        new(id, total, paid, Math.Max(0, total - paid), Math.Max(0, paid - total), Math.Max(0, pending));
}
