namespace RealEase.Domain.Entities
{
    public class Favorite
    {
        public long Id { get; set; }
        public Guid UserId { get; set; }
        public long PropertyId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
