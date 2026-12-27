using System;
using System.ComponentModel.DataAnnotations;

namespace RealEase.Application.Dtos.Visit
{
    public class VisitDto
    {
        public long Id { get; set; }

        [Range(1, long.MaxValue)]
        public long PropertyId { get; set; }

        public Guid UserId { get; set; } // Ajustado a Guid para la relación con Users
        public DateTime VisitDate { get; set; }

        [StringLength(40)]
        public string? Status { get; set; }

        [StringLength(1000)]
        public string? Notes { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
