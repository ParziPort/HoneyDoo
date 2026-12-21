using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HoneyDoo.Web.Migrations
{
    /// <inheritdoc />
    public partial class PB017AssignmentIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_HouseholdId",
                table: "Tasks");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_HouseholdId_AssignedUserId",
                table: "Tasks",
                columns: new[] { "HouseholdId", "AssignedUserId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Tasks_HouseholdMembers_HouseholdId_AssignedUserId",
                table: "Tasks",
                columns: new[] { "HouseholdId", "AssignedUserId" },
                principalTable: "HouseholdMembers",
                principalColumns: new[] { "HouseholdId", "UserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Tasks_HouseholdMembers_HouseholdId_AssignedUserId",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_HouseholdId_AssignedUserId",
                table: "Tasks");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_HouseholdId",
                table: "Tasks",
                column: "HouseholdId");
        }
    }
}
