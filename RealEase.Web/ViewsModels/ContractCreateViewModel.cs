using RealEase.Application.Dtos.Contract;
using RealEase.Application.Dtos.Property;

namespace RealEase.Web.ViewsModels;

public sealed class ContractCreateViewModel
{
    public List<ContractClientDto> Clients { get; set; } = [];
    public List<PropertyDto> Properties { get; set; } = [];
    public Guid? SelectedClientId { get; set; }
    public long? SelectedPropertyId { get; set; }
}
