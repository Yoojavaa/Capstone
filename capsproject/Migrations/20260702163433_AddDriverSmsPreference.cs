using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace capsproject.Migrations
{
    /// <inheritdoc />
    public partial class AddDriverSmsPreference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlertSmsEnabled",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlertSmsEnabled",
                table: "AspNetUsers");
        }
    }
}
