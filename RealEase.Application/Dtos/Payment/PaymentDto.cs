using System;
using System.ComponentModel.DataAnnotations;

namespace RealEase.Application.Dtos.Payment
{
    public class PaymentDto
    {
        public long Id { get; set; }
        public long? ContractId { get; set; }
        public Guid TenantId { get; set; }
        public DateTime PaymentDate { get; set; }

        [Range(typeof(decimal), "0.01", "9999999999.99")]
        public decimal Amount { get; set; }

        [Required, StringLength(60)]
        public string PaymentMethod { get; set; } = string.Empty;

        [StringLength(40)]
        public string Status { get; set; } = string.Empty;
    }
}
