using System.Net.Http.Headers;
using System.Net.Http.Json;
using RealEase.Application.Dtos.AgentInquiry;
using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Payment;
using RealEase.Application.Dtos.Property;
using RealEase.Application.Dtos.User;
using RealEase.Application.Dtos.Visit;
using RealEase.Web.Models;

namespace RealEase.Web.Services;

public sealed class RealEaseApiClient(HttpClient httpClient, IHttpClientFactory? clientFactory = null)
{
    public async Task<ContractFormOptionsDto> GetContractFormOptionsAsync(CancellationToken cancellationToken = default)
    {
        using var client = clientFactory?.CreateClient("ContractForm")
            ?? throw new InvalidOperationException("ContractForm HTTP client is not configured.");
        return await client.GetFromJsonAsync<ContractFormOptionsDto>("api/Contracts/form-options", cancellationToken)
            ?? throw new InvalidOperationException("The API returned empty contract options.");
    }
    public Task<PropertyDto?> GetPropertyAsync(long id, CancellationToken cancellationToken = default) => GetOptionalAsync<PropertyDto>($"api/Properties/{id}", cancellationToken);
    public Task<PropertyDto?> GetManagedPropertyAsync(long id, CancellationToken cancellationToken = default) => GetOptionalAsync<PropertyDto>($"api/Properties/manage/{id}", cancellationToken);
    public Task<UserDto?> GetUserAsync(Guid id, CancellationToken cancellationToken = default) => GetOptionalAsync<UserDto>($"api/Users/{id}", cancellationToken);

    public async Task<CurrentUserModel?> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("api/Auth/me", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            return null;

        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CurrentUserModel>(cancellationToken: cancellationToken);
    }

    public async Task<CurrentUserModel?> GetCurrentUserWithTokenAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/Auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            return null;

        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CurrentUserModel>(cancellationToken: cancellationToken);
    }
    public Task<VisitDto?> GetVisitAsync(long id, CancellationToken cancellationToken = default) => GetOptionalAsync<VisitDto>($"api/Visits/{id}", cancellationToken);
    public Task<ContractDto?> GetContractAsync(long id, CancellationToken cancellationToken = default) => GetOptionalAsync<ContractDto>($"api/Contracts/{id}", cancellationToken);
    public Task<ContractBalanceDto?> GetContractBalanceAsync(long contractId, CancellationToken cancellationToken = default) => GetOptionalAsync<ContractBalanceDto>($"api/Contracts/{contractId}/balance", cancellationToken);
    public async Task<List<BookedDateRangeDto>> GetBookedDatesAsync(long propertyId, CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<BookedDateRangeDto>>($"api/Contracts/booked-dates/{propertyId}", cancellationToken) ?? [];

    public Task<InstantRentApiResponse> InstantRentAsync(
        long propertyId,
        DateTime startDate,
        DateTime endDate,
        bool acceptedTerms,
        string? paymentMethod,
        CancellationToken cancellationToken = default) =>
        PostAsync<object, InstantRentApiResponse>("api/Contracts/instant-rent", new
        {
            PropertyId = propertyId,
            StartDate = startDate,
            EndDate = endDate,
            AcceptedTerms = acceptedTerms,
            PaymentMethod = paymentMethod
        }, cancellationToken);

    public Task<PaymentDto?> GetPaymentAsync(long id, CancellationToken cancellationToken = default) => GetOptionalAsync<PaymentDto>($"api/Payments/{id}", cancellationToken);

    public Task<long> SubmitClientPaymentAsync(long contractId, decimal amount, string paymentMethod, CancellationToken cancellationToken = default) =>
        PostAsync<object, long>("api/Payments/mine", new { ContractId = contractId, Amount = amount, PaymentMethod = paymentMethod }, cancellationToken);

    public Task VerifyPaymentAsync(long paymentId, string status, CancellationToken cancellationToken = default) =>
        PutAsync($"api/Payments/{paymentId}/verify", new { Status = status }, cancellationToken);

    public Task CancelContractAsync(long contractId, CancellationToken cancellationToken = default) =>
        PostAsync($"api/Contracts/{contractId}/cancel", new { }, cancellationToken);

    public Task CancelVisitAsync(long visitId, CancellationToken cancellationToken = default) =>
        PostAsync($"api/Visits/{visitId}/cancel", new { }, cancellationToken);

    public async Task<List<long>> GetFavoriteIdsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<long>>("api/Favorites", cancellationToken) ?? [];

    public Task AddFavoriteAsync(long propertyId, CancellationToken cancellationToken = default) =>
        PostAsync($"api/Favorites/{propertyId}", new { }, cancellationToken);

    public Task RemoveFavoriteAsync(long propertyId, CancellationToken cancellationToken = default) =>
        DeleteAsync($"api/Favorites/{propertyId}", cancellationToken);

    public async Task<object> UploadPropertyImageAsync(MultipartFormDataContent content, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsync("api/Properties/upload-image", content, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<object>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("La API devolvió una respuesta vacía al subir la imagen.");
    }

    public Task ChangeUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default) =>
        PutAsync($"api/Users/{userId}/password", new { NewPassword = newPassword }, cancellationToken);

    public Task SendPasswordResetAsync(Guid userId, CancellationToken cancellationToken = default) =>
        PostAsync($"api/Users/{userId}/password-reset", new { }, cancellationToken);

    public async Task<List<PropertyDto>> GetPropertiesAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<PropertyDto>>("api/Properties/manage", cancellationToken) ?? [];

    public async Task<List<PropertyDto>> GetPublicPropertiesAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<PropertyDto>>("api/Properties", cancellationToken) ?? [];

    public async Task<List<PropertyDto>> GetAgentPropertiesAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<PropertyDto>>("api/Properties/mine", cancellationToken) ?? [];

    public async Task<List<VisitDto>> GetVisitsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<VisitDto>>("api/Visits", cancellationToken) ?? [];

    public async Task<List<ContractDto>> GetContractsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<ContractDto>>("api/Contracts", cancellationToken) ?? [];

    public async Task<List<ContractClientDto>> GetContractClientsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<ContractClientDto>>("api/Contracts/clients", cancellationToken) ?? [];

    public async Task<List<UserDto>> GetUsersAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<UserDto>>("api/Users", cancellationToken) ?? [];

    public async Task<List<PaymentDto>> GetPaymentsAsync(CancellationToken cancellationToken = default) =>
        await httpClient.GetFromJsonAsync<List<PaymentDto>>("api/Payments", cancellationToken) ?? [];

    public async Task<List<AgentInquiryDetailsDto>> GetInquiriesAsync(string? status = null, CancellationToken cancellationToken = default)
    {
        var endpoint = string.IsNullOrWhiteSpace(status) || status == "all"
            ? "api/AgentInquiries"
            : $"api/AgentInquiries?status={Uri.EscapeDataString(status)}";
        return await httpClient.GetFromJsonAsync<List<AgentInquiryDetailsDto>>(endpoint, cancellationToken) ?? [];
    }

    public Task UpdateInquiryStatusAsync(long id, string status, CancellationToken cancellationToken = default) =>
        PutAsync($"api/AgentInquiries/{id}/status", new UpdateInquiryStatusDto { Status = status }, cancellationToken);

    public async Task DeleteAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.DeleteAsync(endpoint, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<TResponse> PostAsync<TRequest, TResponse>(
        string endpoint,
        TRequest value,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(endpoint, value, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty response.");
    }

    public async Task PutAsync<TRequest>(
        string endpoint,
        TRequest value,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PutAsJsonAsync(endpoint, value, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task PostAsync<TRequest>(
        string endpoint,
        TRequest value,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(endpoint, value, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<TResponse> GetAsync<TResponse>(
        string endpoint,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(endpoint, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The API returned an empty response.");
    }

    private async Task<T?> GetOptionalAsync<T>(string endpoint, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(endpoint, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return default;

        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Igual que EnsureSuccessStatusCode, pero conserva el mensaje que devuelve la API
    /// (por ejemplo, el motivo de un 400) para poder mostrárselo al usuario.
    /// </summary>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var message = string.IsNullOrWhiteSpace(body) || body.Length > 500
            ? $"La API respondió {(int)response.StatusCode} ({response.ReasonPhrase})."
            : body.Trim().Trim('"');
        throw new HttpRequestException(message, null, response.StatusCode);
    }
}

public sealed record InstantRentApiResponse(long ContractId, long? PaymentId, decimal TotalAmount);
