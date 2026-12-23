using RealEase.Domain.Entities;

namespace RealEase.Web.ViewsModels
{
    public class UsersViewModel
    {
        public List<User> ActiveUsers { get; set; } = [];

        public List<User> AllUsers { get; set; } = [];
    }



}