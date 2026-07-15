using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingCompanion.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTradeJournalTrailingFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "LastSwingPoint",
                table: "TradeJournals",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "T1Booked",
                table: "TradeJournals",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "TrailedStopLoss",
                table: "TradeJournals",
                type: "decimal(18,2)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastSwingPoint",
                table: "TradeJournals");

            migrationBuilder.DropColumn(
                name: "T1Booked",
                table: "TradeJournals");

            migrationBuilder.DropColumn(
                name: "TrailedStopLoss",
                table: "TradeJournals");
        }
    }
}
