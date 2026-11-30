using System.ComponentModel.DataAnnotations;

namespace HoneyDoo.Web.Models
{
    public class TaskItem
    {
        [Key]
        public int TaskId { get; set; }

        public int HouseholdId { get; set; }

        public string? AssignedUserId { get; set; }

        [Required]
        public string Title { get; set; } = string.Empty;

        public string? Description { get; set; }

        public DateTime? DueDate { get; set; }

        public string Status { get; set; } = "Pending";

        public string Priority { get; set; } = "Normal";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedAt { get; set; }

        public Household Household { get; set; } = null!;
    }
}