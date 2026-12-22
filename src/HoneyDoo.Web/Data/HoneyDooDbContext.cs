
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

        // Sprint 2: Household membership
        public DbSet<HouseholdMember> HouseholdMembers { get; set; }

        // Sprint 2: User registration
        public DbSet<UserAccount> UserAccounts { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Households
            modelBuilder.Entity<Household>()
                .HasKey(h => h.HouseholdId);

            // Tasks
            modelBuilder.Entity<TaskItem>()
                .HasKey(t => t.TaskId);

            // Each task belongs to one household.
            modelBuilder.Entity<TaskItem>()
                .HasOne(t => t.Household)
                .WithMany()
                .HasForeignKey(t => t.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);

            // Sprint 2: Household Members
            modelBuilder.Entity<HouseholdMember>()
                .HasKey(hm => new
                {
                    hm.HouseholdId,
                    hm.UserId
                });

            modelBuilder.Entity<HouseholdMember>()
                .HasOne(hm => hm.Household)
                .WithMany()
                .HasForeignKey(hm => hm.HouseholdId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<HouseholdMember>()
                .Property(hm => hm.UserId)
                .IsRequired()
                .HasMaxLength(450);

            modelBuilder.Entity<HouseholdMember>()
                .Property(hm => hm.Role)
                .IsRequired()
                .HasMaxLength(50);

            // Sprint 2: User accounts
            modelBuilder.Entity<UserAccount>()
                .HasKey(u => u.UserId);

            modelBuilder.Entity<UserAccount>()
                .Property(u => u.UserId)
                .HasMaxLength(450);

            modelBuilder.Entity<UserAccount>()
                .Property(u => u.FirstName)
                .IsRequired();

            modelBuilder.Entity<UserAccount>()
                .Property(u => u.Email)
                .IsRequired();

            modelBuilder.Entity<UserAccount>()
                .HasIndex(u => u.Email)
                .IsUnique();

            modelBuilder.Entity<UserAccount>()
                .Property(u => u.PasswordHash)
                .IsRequired();
            // PB-017: Task assignment integrity.
            //
            // An assigned user must belong to the same
            // household as the task.
            //
            // AssignedUserId may be null for unassigned tasks.
            //
            // Prevent removal of a household membership while
            // tasks in that household still reference the member.
            //
            // ClientNoAction prevents EF Core from automatically
            // clearing tracked task assignments during deletion.
            // The database foreign key provides protection
            // against concurrent writes.
            modelBuilder.Entity<TaskItem>()
                .HasOne<HouseholdMember>()
                .WithMany()
                .HasForeignKey(t => new
                {
                    t.HouseholdId,
                    t.AssignedUserId
                })
                .OnDelete(DeleteBehavior.ClientNoAction);
        }
    }
}
