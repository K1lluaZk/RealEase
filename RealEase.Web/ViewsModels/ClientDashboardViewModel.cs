using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Dtos.Visit;

namespace RealEase.Web.ViewsModels;

public sealed class ClientDashboardViewModel
{
    public string ClientName { get; set; } = string.Empty;
    public string ClientEmail { get; set; } = string.Empty;
    public List<ContractDto> Contracts { get; set; } = [];
    public Dictionary<long, ContractBalanceDto> Balances { get; set; } = [];
    public List<PaymentDto> Payments { get; set; } = [];
    public List<VisitDto> Visits { get; set; } = [];
    public decimal TotalPendingBalance { get; set; }
    public int PendingPaymentsCount { get; set; }
}
