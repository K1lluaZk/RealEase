using RealEase.Domain.Entities;

namespace RealEase.Web.ViewsModels
{
    public class PropertiesViewModel
    {

        public List<Property> ActiveProperties { get; set; } = [];

        public List<Property> AllProperties { get; set; } = [];
    }



}