
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace HoneyDoo.Web.Services
{
    public class HouseholdMemberService
    {
        private readonly HoneyDooDbContext _db;

        public HouseholdMemberService(HoneyDooDbContext db)
        {
            _db = db;
        }

        // Add a user to an existing household.
        public async Task<HouseholdMember> AddMemberAsync(
            int householdId,
            string userId,
            string role = "Member")
        {
            ValidateHouseholdId(householdId);
            userId = ValidateUserId(userId);

            if (string.IsNullOrWhiteSpace(role))
                throw new ArgumentException("Role is required.");

            role = role.Trim();

            if (role.Length > 50)
                throw new ArgumentException(
                    "Role cannot exceed 50 characters.");

            bool householdExists = await _db.Households
                .AnyAsync(h => h.HouseholdId == householdId);

            if (!householdExists)
                throw new ArgumentException(
                    "Household does not exist.");

            bool alreadyMember = await _db.HouseholdMembers
                .AnyAsync(m =>
                    m.HouseholdId == householdId &&
                    m.UserId == userId);

            if (alreadyMember)
                throw new InvalidOperationException(
                    "User is already a member of this household.");

            var member = new HouseholdMember
            {
                HouseholdId = householdId,
                UserId = userId,
                Role = role,
                JoinedAt = DateTime.UtcNow
            };

            _db.HouseholdMembers.Add(member);
            await _db.SaveChangesAsync();

            return member;
        }

        // Retrieve all members belonging to a household.
        public async Task<List<HouseholdMember>>
            GetMembersForHouseholdAsync(int householdId)
        {
            ValidateHouseholdId(householdId);

            return await _db.HouseholdMembers
                .AsNoTracking()
                .Where(m => m.HouseholdId == householdId)
                .OrderBy(m => m.UserId)
                .ToListAsync();
        }

        // Check whether a user belongs to a household.
        public async Task<bool> IsMemberAsync(
            int householdId,
            string userId)
        {
            ValidateHouseholdId(householdId);
            userId = ValidateUserId(userId);

            return await _db.HouseholdMembers
                .AnyAsync(m =>
                    m.HouseholdId == householdId &&
                    m.UserId == userId);
        }

        // PB-017: Remove a household member only when
        // they have no tasks assigned in that household.
        public async Task<bool> RemoveMemberAsync(
            int householdId,
            string userId)
        {
            ValidateHouseholdId(householdId);
            userId = ValidateUserId(userId);

            var member = await _db.HouseholdMembers
                .FindAsync(householdId, userId);

            if (member == null)
                return false;

            // Check assignments in this household only.
            // The same user may belong to other households.
            bool hasAssignedTasks = await _db.Tasks
                .AnyAsync(t =>
                    t.HouseholdId == householdId &&
                    t.AssignedUserId == userId);

            if (hasAssignedTasks)
            {
                throw new InvalidOperationException(
                    "This member still has assigned tasks. " +
                    "Reassign or unassign their tasks before " +
                    "removing them from the household.");
            }

            _db.HouseholdMembers.Remove(member);

            try
            {
                await _db.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is SqliteException sqlite &&
                      sqlite.SqliteErrorCode == 19 &&
                      sqlite.SqliteExtendedErrorCode == 787)
            {
                // Another operation may have assigned a task
                // after our check but before the DELETE.
                // The database foreign key prevents removal.
                //
                // Restore the tracked entity state so this
                // context does not retain a pending deletion.
                _db.Entry(member).State = EntityState.Unchanged;

                throw new InvalidOperationException(
                    "This member cannot be removed because " +
                    "they have assigned tasks. Reassign or " +
                    "unassign those tasks first.",
                    ex);
            }
        }

        // Validate household identifiers.
        private static void ValidateHouseholdId(int householdId)
        {
            if (householdId <= 0)
                throw new ArgumentException(
                    "A valid household ID is required.");
        }

        // Validate the user identifier.
        private static string ValidateUserId(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new ArgumentException(
                    "User ID is required.");

            userId = userId.Trim();

            if (userId.Length > 450)
                throw new ArgumentException(
                    "User ID cannot exceed 450 characters.");

            return userId;
        }
    }
}
