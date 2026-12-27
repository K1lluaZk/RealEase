using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Dtos.Visit;
using RealEase.Domain.Models;
using RealEase.Web.Services;
using RealEase.Web.ViewsModels;

namespace RealEase.Web.Controllers;

[Authorize(Roles = UserRoles.Client)]
public sealed class ClientController(
    RealEaseApiClient api,
    ILogger<ClientController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Dashboard(CancellationToken cancellationToken)
    {
        List<ContractDto> contracts = [];
        List<PaymentDto> payments = [];
        List<VisitDto> visits = [];
        var balances = new Dictionary<long, ContractBalanceDto>();

        try
        {
            contracts = await api.GetContractsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "No se pudieron cargar los contratos del cliente.");
            ViewData["ApiError"] = "No se pudieron cargar algunos datos de tu cuenta. Inténtalo de nuevo en unos instantes.";
        }

        try
        {
            payments = await api.GetPaymentsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "No se pudieron cargar los pagos del cliente.");
        }

        try
        {
            visits = await api.GetVisitsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "No se pudieron cargar las visitas del cliente.");
        }

        foreach (var contract in contracts)
        {
            var paid = payments
                .Where(p => p.ContractId == contract.Id &&
                    string.Equals(PaymentStatuses.Normalize(p.Status), PaymentStatuses.Completed, StringComparison.OrdinalIgnoreCase))
                .Sum(p => p.Amount);
            balances[contract.Id] = ContractBalanceDto.Calculate(contract.Id, contract.TotalAmount, paid);
        }

        var pendingBalance = contracts
            .Where(c => !string.Equals(ContractStatuses.Normalize(c.Status), ContractStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
            .Sum(c => balances.TryGetValue(c.Id, out var b) ? b.Outstanding : 0m);

        var viewModel = new ClientDashboardViewModel
        {
            ClientName = User.Identity?.Name ?? "Cliente",
            ClientEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            Contracts = contracts.OrderByDescending(c => c.Id).ToList(),
            Balances = balances,
            Payments = payments.OrderByDescending(p => p.PaymentDate).ToList(),
            Visits = visits.OrderBy(v => v.VisitDate).ToList(),
            TotalPendingBalance = pendingBalance,
            PendingPaymentsCount = payments.Count(p =>
                string.Equals(PaymentStatuses.Normalize(p.Status), PaymentStatuses.Pending, StringComparison.OrdinalIgnoreCase))
        };

        return View(viewModel);
    }
}
