using System;

namespace HoneyDoo.Web.Models
{
    public class HouseholdMember
    {
        public int HouseholdId { get; set; }

        // Matches the string-based user identifier
        // currently used by TaskItem.
        public string UserId { get; set; } = string.Empty;

        public string Role { get; set; } = "Member";

        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

        public Household Household { get; set; } = null!;
    }
}
