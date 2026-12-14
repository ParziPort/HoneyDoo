
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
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

        // Remove an existing household membership.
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

            _db.HouseholdMembers.Remove(member);
            await _db.SaveChangesAsync();

            return true;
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
