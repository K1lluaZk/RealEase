using RealEase.Application.Dtos.Property;

namespace RealEase.Application.Dtos.Contract;

public sealed record ContractFormOptionsDto(List<ContractClientDto> Clients, List<PropertyDto> Properties);
