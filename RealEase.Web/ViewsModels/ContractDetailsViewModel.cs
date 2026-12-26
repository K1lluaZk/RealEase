using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;

namespace RealEase.Web.ViewsModels;

public sealed class ContractDetailsViewModel
{
    public ContractDto Contract { get; set; } = new();
    public ContractBalanceDto Balance { get; set; } = new(0, 0m, 0m, 0m, 0m);
    public List<PaymentDto> Payments { get; set; } = [];
}
