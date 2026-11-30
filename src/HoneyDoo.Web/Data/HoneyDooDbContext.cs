using Microsoft.EntityFrameworkCore;
using HoneyDoo.Web.Models;

namespace HoneyDoo.Web.Data
{
    public class HoneyDooDbContext : DbContext
    {
        public HoneyDooDbContext(
            DbContextOptions<HoneyDooDbContext> options)
            : base(options)
        {
        }

        public DbSet<Household> Households { get; set; }

        public DbSet<TaskItem> Tasks { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Household>()
                .HasKey(h => h.HouseholdId);

            modelBuilder.Entity<TaskItem>()
                .HasKey(t => t.TaskId);

            modelBuilder.Entity<TaskItem>()
                .HasOne(t => t.Household)
                .WithMany()
                .HasForeignKey(t => t.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}