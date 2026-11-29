using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrdenManualYReintentos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReintentarDesdeUtc",
                table: "preparaciones_postulacion",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PosicionManual",
                table: "empleos_pendientes",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReintentarDesdeUtc",
                table: "preparaciones_postulacion");

            migrationBuilder.DropColumn(
                name: "PosicionManual",
                table: "empleos_pendientes");
        }
    }
}
