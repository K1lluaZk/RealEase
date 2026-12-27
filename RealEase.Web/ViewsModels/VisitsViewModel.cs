using RealEase.Domain.Entities;

namespace RealEase.Web.ViewsModels
{
    public class VisitsViewModel
    {

        public List<Visit> ActiveVisits { get; set; } = [];

        public List<Visit> AllVisits { get; set; } = [];
    }



}