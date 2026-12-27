using RealEase.Domain.Entities;

namespace RealEase.Web.ViewsModels
{
    public class ContractsViewModel
    {

        public List<Contract> ActiveContracts { get; set; } = [];

        public List<Contract> AllContracts { get; set; } = [];
    }



}