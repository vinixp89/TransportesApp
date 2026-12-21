using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransportesApp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EntregaAjudanteCaixasPeso : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PesoEstimadoKg",
                table: "Corridas",
                type: "numeric(10,1)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PrecisaAjudante",
                table: "Corridas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "QuantidadeCaixas",
                table: "Corridas",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PesoEstimadoKg",
                table: "Corridas");

            migrationBuilder.DropColumn(
                name: "PrecisaAjudante",
                table: "Corridas");

            migrationBuilder.DropColumn(
                name: "QuantidadeCaixas",
                table: "Corridas");
        }
    }
}
