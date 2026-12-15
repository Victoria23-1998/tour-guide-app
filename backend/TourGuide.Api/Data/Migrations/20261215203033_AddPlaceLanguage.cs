using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TourGuide.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPlaceLanguage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "Places",
                type: "varchar(10)",
                maxLength: 10,
                nullable: false,
                // Places saved before this migration have English Wikipedia titles.
                // /nearby updates them to the preferred language the next time it shows them.
                defaultValue: "en");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Language",
                table: "Places");
        }
    }
}
