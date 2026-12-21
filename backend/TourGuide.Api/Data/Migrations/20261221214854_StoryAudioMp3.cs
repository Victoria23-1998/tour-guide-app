using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TourGuide.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class StoryAudioMp3 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Not RenameColumn: the MySQL provider writes "CHANGE ... longblob NOT NULL DEFAULT X''", and MySQL
            // refuses a default on a BLOB column. RENAME COLUMN (MySQL 8) keeps the type and the data as they are.
            migrationBuilder.Sql("ALTER TABLE `StoryAudios` RENAME COLUMN `Wav` TO `Data`;");

            migrationBuilder.AddColumn<string>(
                name: "ContentType",
                table: "StoryAudios",
                type: "varchar(50)",
                maxLength: 50,
                nullable: false,
                // Recordings saved before this migration are WAV.
                defaultValue: "audio/wav");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContentType",
                table: "StoryAudios");

            migrationBuilder.Sql("ALTER TABLE `StoryAudios` RENAME COLUMN `Data` TO `Wav`;");
        }
    }
}
