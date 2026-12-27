using System;
using System.ComponentModel.DataAnnotations;

namespace RealEase.Application.Dtos.User
{
    public class UserDto
    {
        public Guid Id { get; set; }

        [Required, StringLength(100)]
        public string FirstName { get; set; } = string.Empty;

        [Required, StringLength(100)]
        public string LastName { get; set; } = string.Empty;

        [Required, EmailAddress, StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [Phone, StringLength(40)]
        public string? PhoneNumber { get; set; }

        [StringLength(250)]
        public string? ServiceArea { get; set; }

        [Required, StringLength(40)]
        public string Role { get; set; } = string.Empty;

        public bool IsActive { get; set; }
        public bool EmailConfirmed { get; set; } = true;
        public DateTime? LastSignInAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
