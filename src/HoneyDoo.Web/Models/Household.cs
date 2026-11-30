namespace HoneyDoo.Web.Models
{
    public class Household
    {
        public int HouseholdId { get; set; }

        public string HouseholdName { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}