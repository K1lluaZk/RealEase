using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Property;

namespace RealEase.Web.ViewsModels;

public sealed class ContractCreateViewModel
{
    public List<ContractClientDto> Clients { get; init; } = [];
    public List<PropertyDto> Properties { get; init; } = [];
}
