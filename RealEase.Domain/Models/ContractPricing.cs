namespace RealEase.Domain.Models;

public static class ContractTypes
{
    public const string Rent = "rent";
    public const string Sale = "sale";

    public static string Normalize(string? listingType) =>
        string.Equals(listingType?.Trim(), Sale, StringComparison.OrdinalIgnoreCase)
            ? Sale
            : Rent;
}

public static class ContractPricing
{
    public static bool TryCalculate(
        string? listingType,
        decimal pricePerNight,
        decimal? salePrice,
        DateTime startDate,
        DateTime endDate,
        out decimal expectedTotal,
        out string? error)
    {
        expectedTotal = 0m;
        error = null;

        var type = ContractTypes.Normalize(listingType);
        if (type == ContractTypes.Sale)
        {
            if (endDate.Date < startDate.Date)
            {
                error = "En un contrato de compraventa la fecha de cierre no puede ser anterior a la fecha del acuerdo.";
                return false;
            }

            if (!salePrice.HasValue || salePrice.Value <= 0m)
            {
                error = "La propiedad en venta no tiene un precio de venta válido configurado.";
                return false;
            }

            expectedTotal = decimal.Round(salePrice.Value, 2, MidpointRounding.AwayFromZero);
            return true;
        }

        var nights = (endDate.Date - startDate.Date).Days;
        if (nights <= 0)
        {
            error = "En un contrato de alquiler la fecha de fin debe ser posterior a la fecha de inicio.";
            return false;
        }

        if (pricePerNight <= 0m)
        {
            error = "La propiedad en alquiler no tiene una tarifa por noche válida configurada.";
            return false;
        }

        expectedTotal = decimal.Round(nights * pricePerNight, 2, MidpointRounding.AwayFromZero);
        return true;
    }
}
