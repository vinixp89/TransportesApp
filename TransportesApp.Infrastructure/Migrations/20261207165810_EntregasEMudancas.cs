using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransportesApp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EntregasEMudancas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Modalidade",
                table: "Motoristas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "VeiculoEntrega",
                table: "Motoristas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescricaoCarga",
                table: "Corridas",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TipoServico",
                table: "Corridas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "VeiculoEntrega",
                table: "Corridas",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Modalidade",
                table: "Motoristas");

            migrationBuilder.DropColumn(
                name: "VeiculoEntrega",
                table: "Motoristas");

            migrationBuilder.DropColumn(
                name: "DescricaoCarga",
                table: "Corridas");

            migrationBuilder.DropColumn(
                name: "TipoServico",
                table: "Corridas");

            migrationBuilder.DropColumn(
                name: "VeiculoEntrega",
                table: "Corridas");
        }
    }
}
