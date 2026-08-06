using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace capsproject.Migrations
{
    /// <inheritdoc />
    public partial class AddUserVehicleFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VehicleBrand",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "VehicleModel",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "VehicleName",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "VehicleProfileId",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "VehicleMaxWadingDepthCm",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VehicleBrand",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehicleModel",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehicleName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehicleProfileId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehicleMaxWadingDepthCm",
                table: "AspNetUsers");
        }
    }
}
