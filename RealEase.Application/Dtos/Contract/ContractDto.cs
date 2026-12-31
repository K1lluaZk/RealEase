using System;
using System.ComponentModel.DataAnnotations;

namespace RealEase.Application.Dtos.Contract
{
    public class ContractDto
    {
        public long Id { get; set; }
        public Guid ClientId { get; set; }
        public Guid? AgentId { get; set; }

        [Range(1, long.MaxValue)]
        public long PropertyId { get; set; }

        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }

        [Range(typeof(decimal), "0.01", "9999999999.99")]
        public decimal TotalAmount { get; set; }

        [StringLength(40)]
        public string Status { get; set; } = string.Empty;

        public string ContractType { get; set; } = "rent";
        public string? PropertyTitle { get; set; }
        public string? PropertyCity { get; set; }
        public decimal? PropertyUnitPrice { get; set; }
    }

    public sealed record BookedDateRangeDto(DateTime StartDate, DateTime EndDate);
}
