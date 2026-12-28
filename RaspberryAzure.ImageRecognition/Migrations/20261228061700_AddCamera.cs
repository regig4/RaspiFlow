using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaspberryAzure.ImageRecognition.Migrations
{
    /// <inheritdoc />
    public partial class AddCamera : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every photo stored so far came from the Raspberry Pi.
            migrationBuilder.AddColumn<string>(
                name: "Camera",
                table: "SceneSnapshots",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "pi");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Camera",
                table: "SceneSnapshots");
        }
    }
}
