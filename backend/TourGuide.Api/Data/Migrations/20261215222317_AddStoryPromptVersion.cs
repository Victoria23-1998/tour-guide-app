using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TourGuide.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStoryPromptVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PromptVersion",
                table: "Stories",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PromptVersion",
                table: "Stories");
        }
    }
}
