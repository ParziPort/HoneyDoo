
using HoneyDoo.Web.Data;
using HoneyDoo.Web.Models;
using HoneyDoo.Web.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HoneyDoo.Web.Tests
{
    public class HouseholdMemberServiceTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly HoneyDooDbContext _db;
        private readonly HouseholdMemberService _service;

        public HouseholdMemberServiceTests()
        {
            // Each test receives a fresh SQLite database.
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();

            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(_connection)
                .Options;

            _db = new HoneyDooDbContext(options);
            _db.Database.EnsureCreated();

            _service = new HouseholdMemberService(_db);
        }

        private async Task<int> CreateHouseholdAsync(
            string name = "Test Household")
        {
            var household = new Household
            {
                HouseholdName = name
            };

            _db.Households.Add(household);
            await _db.SaveChangesAsync();

            return household.HouseholdId;
        }

        [Fact]
        public async Task CanAddHouseholdMember()
        {
            int householdId = await CreateHouseholdAsync();

            var member = await _service.AddMemberAsync(
                householdId, "user-101");

            Assert.Equal(householdId, member.HouseholdId);
            Assert.Equal("user-101", member.UserId);
            Assert.Equal("Member", member.Role);

            Assert.Single(await _db.HouseholdMembers.ToListAsync());
        }

        [Fact]
        public async Task RejectsDuplicateHouseholdMember()
        {
            int householdId = await CreateHouseholdAsync();

            await _service.AddMemberAsync(householdId, "user-101");

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => _service.AddMemberAsync(
                    householdId, "user-101"));

            Assert.Equal(1, await _db.HouseholdMembers.CountAsync());
        }

        [Fact]
        public async Task RejectsNonexistentHousehold()
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(999, "user-101"));

            Assert.Empty(await _db.HouseholdMembers.ToListAsync());
        }

        [Fact]
        public async Task OnlyReturnsMembersOfRequestedHousehold()
        {
            int firstHousehold = await CreateHouseholdAsync("Smith");
            int secondHousehold = await CreateHouseholdAsync("Johnson");

            await _service.AddMemberAsync(firstHousehold, "user-101");
            await _service.AddMemberAsync(firstHousehold, "user-102");
            await _service.AddMemberAsync(secondHousehold, "user-201");

            var members = await _service
                .GetMembersForHouseholdAsync(firstHousehold);

            Assert.Equal(2, members.Count);
            Assert.All(members, m =>
                Assert.Equal(firstHousehold, m.HouseholdId));

            Assert.DoesNotContain(members, m =>
                m.UserId == "user-201");
        }

        [Fact]
        public async Task CanCheckHouseholdMembership()
        {
            int householdId = await CreateHouseholdAsync();

            await _service.AddMemberAsync(householdId, "user-101");

            Assert.True(await _service.IsMemberAsync(
                householdId, "user-101"));

            Assert.False(await _service.IsMemberAsync(
                householdId, "user-999"));
        }

        [Fact]
        public async Task CanRemoveHouseholdMember()
        {
            int householdId = await CreateHouseholdAsync();

            await _service.AddMemberAsync(householdId, "user-101");

            bool removed = await _service.RemoveMemberAsync(
                householdId, "user-101");

            Assert.True(removed);

            Assert.False(await _service.IsMemberAsync(
                householdId, "user-101"));

            Assert.Empty(await _db.HouseholdMembers.ToListAsync());
        }

        [Fact]
        public async Task RemovingNonexistentMemberReturnsFalse()
        {
            int householdId = await CreateHouseholdAsync();

            bool removed = await _service.RemoveMemberAsync(
                householdId, "missing-user");

            Assert.False(removed);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task RejectsBlankUserIds(string userId)
        {
            int householdId = await CreateHouseholdAsync();

            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(
                    householdId, userId));
        }

        [Fact]
        public async Task RejectsUserIdsOver450Characters()
        {
            int householdId = await CreateHouseholdAsync();

            string longUserId = new string('x', 451);

            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(
                    householdId, longUserId));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public async Task RejectsInvalidHouseholdIds(int householdId)
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(
                    householdId, "user-101"));
        }

        [Fact]
        public async Task RejectsInvalidRole()
        {
            int householdId = await CreateHouseholdAsync();

            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(
                    householdId, "user-101", "   "));

            await Assert.ThrowsAsync<ArgumentException>(
                () => _service.AddMemberAsync(
                    householdId, "user-101",
                    new string('R', 51)));
        }

        [Fact]
        public async Task MembershipPersistsAcrossDbContexts()
        {
            int householdId = await CreateHouseholdAsync();

            await _service.AddMemberAsync(
                householdId, "user-101", "Admin");

            // Open another DbContext against the same SQLite database.
            var options = new DbContextOptionsBuilder<HoneyDooDbContext>()
                .UseSqlite(_connection)
                .Options;

            await using var secondDb = new HoneyDooDbContext(options);

            var savedMember = await secondDb.HouseholdMembers
                .AsNoTracking()
                .SingleAsync(m =>
                    m.HouseholdId == householdId &&
                    m.UserId == "user-101");

            Assert.Equal("Admin", savedMember.Role);
            Assert.Equal(householdId, savedMember.HouseholdId);
        }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }
    }
}
