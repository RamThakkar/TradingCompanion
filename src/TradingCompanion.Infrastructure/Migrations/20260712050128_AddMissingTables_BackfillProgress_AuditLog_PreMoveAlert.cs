using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TradingCompanion.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingTables_BackfillProgress_AuditLog_PreMoveAlert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TradeJournals_Signals_SignalId",
                table: "TradeJournals");

            migrationBuilder.RenameIndex(
                name: "IX_TradeJournals_SymbolId_EntryTime",
                table: "TradeJournals",
                newName: "IX_Trade_Symbol_EntryTime");

            migrationBuilder.RenameIndex(
                name: "IX_TradeJournals_Status",
                table: "TradeJournals",
                newName: "IX_Trade_Status");

            migrationBuilder.RenameIndex(
                name: "IX_Symbols_Code",
                table: "Symbols",
                newName: "IX_Symbol_Code");

            migrationBuilder.RenameIndex(
                name: "IX_Signals_SymbolId_GeneratedAt",
                table: "Signals",
                newName: "IX_Signal_Symbol_GeneratedAt");

            migrationBuilder.RenameIndex(
                name: "IX_Candle_Symbol_TimeFrame_Timestamp",
                table: "Candles",
                newName: "IX_Candle_Query");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "TradeJournals",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "RiskRewardAchieved",
                table: "TradeJournals",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ProfitAmount",
                table: "TradeJournals",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                table: "TradeJournals",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AngelOneToken",
                table: "Symbols",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<string>(
                name: "Exchange",
                table: "Symbols",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "NSE");

            migrationBuilder.AlterColumn<string>(
                name: "CandlePattern",
                table: "Signals",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ExitPrice",
                table: "Signals",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExitReason",
                table: "Signals",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExitTime",
                table: "Signals",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProfitPoints",
                table: "Signals",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "VIXAverage",
                table: "RegimeLogs",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "EMAPercentage",
                table: "RegimeLogs",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalProfitPoints",
                table: "PerformanceDaily",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalLossPoints",
                table: "PerformanceDaily",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.AlterColumn<decimal>(
                name: "NetProfitPoints",
                table: "PerformanceDaily",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.AlterColumn<decimal>(
                name: "EMA50",
                table: "DailyData",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Category = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    SymbolCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Severity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "Info"),
                    Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BackfillProgress",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SymbolId = table.Column<long>(type: "bigint", nullable: false),
                    TimeFrame = table.Column<int>(type: "int", nullable: false),
                    EarliestDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LatestDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    TotalCandles = table.Column<long>(type: "bigint", nullable: false),
                    IsFullBackfillComplete = table.Column<bool>(type: "bit", nullable: false),
                    LastFetchedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BackfillProgress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BackfillProgress_Symbols_SymbolId",
                        column: x => x.SymbolId,
                        principalTable: "Symbols",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PreMoveAlertRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Symbol = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AlertTime = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    Level = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SignalsDetected = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PredictedDirection = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PriceAtAlert = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ATRAtAlert = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    IsWin = table.Column<bool>(type: "bit", nullable: true),
                    PriceAfter = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    ActualMovePoints = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    CandlesUntilMove = table.Column<int>(type: "int", nullable: true),
                    VerifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VerificationNotes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    HadATRCompression = table.Column<bool>(type: "bit", nullable: false),
                    HadADXRising = table.Column<bool>(type: "bit", nullable: false),
                    HadInsideBar = table.Column<bool>(type: "bit", nullable: false),
                    HadVolumeDryUp = table.Column<bool>(type: "bit", nullable: false),
                    HadEMAConvergence = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PreMoveAlertRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Trade_Symbol_Status",
                table: "TradeJournals",
                columns: new[] { "SymbolId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Symbol_AngelOneToken",
                table: "Symbols",
                column: "AngelOneToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Signal_Active",
                table: "Signals",
                columns: new[] { "SymbolId", "IsTaken", "ExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RegimeLog_Symbol_Active",
                table: "RegimeLogs",
                columns: new[] { "SymbolId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Category",
                table: "AuditLogs",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Category_Symbol_Date",
                table: "AuditLogs",
                columns: new[] { "Category", "SymbolCode", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CreatedAt",
                table: "AuditLogs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_BackfillProgress_Symbol_TimeFrame",
                table: "BackfillProgress",
                columns: new[] { "SymbolId", "TimeFrame" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_TradeJournals_Signals_SignalId",
                table: "TradeJournals",
                column: "SignalId",
                principalTable: "Signals",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TradeJournals_Signals_SignalId",
                table: "TradeJournals");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "BackfillProgress");

            migrationBuilder.DropTable(
                name: "PreMoveAlertRecords");

            migrationBuilder.DropIndex(
                name: "IX_Trade_Symbol_Status",
                table: "TradeJournals");

            migrationBuilder.DropIndex(
                name: "IX_Symbol_AngelOneToken",
                table: "Symbols");

            migrationBuilder.DropIndex(
                name: "IX_Signal_Active",
                table: "Signals");

            migrationBuilder.DropIndex(
                name: "IX_RegimeLog_Symbol_Active",
                table: "RegimeLogs");

            migrationBuilder.DropColumn(
                name: "Exchange",
                table: "Symbols");

            migrationBuilder.DropColumn(
                name: "ExitPrice",
                table: "Signals");

            migrationBuilder.DropColumn(
                name: "ExitReason",
                table: "Signals");

            migrationBuilder.DropColumn(
                name: "ExitTime",
                table: "Signals");

            migrationBuilder.DropColumn(
                name: "ProfitPoints",
                table: "Signals");

            migrationBuilder.RenameIndex(
                name: "IX_Trade_Symbol_EntryTime",
                table: "TradeJournals",
                newName: "IX_TradeJournals_SymbolId_EntryTime");

            migrationBuilder.RenameIndex(
                name: "IX_Trade_Status",
                table: "TradeJournals",
                newName: "IX_TradeJournals_Status");

            migrationBuilder.RenameIndex(
                name: "IX_Symbol_Code",
                table: "Symbols",
                newName: "IX_Symbols_Code");

            migrationBuilder.RenameIndex(
                name: "IX_Signal_Symbol_GeneratedAt",
                table: "Signals",
                newName: "IX_Signals_SymbolId_GeneratedAt");

            migrationBuilder.RenameIndex(
                name: "IX_Candle_Query",
                table: "Candles",
                newName: "IX_Candle_Symbol_TimeFrame_Timestamp");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "TradeJournals",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "RiskRewardAchieved",
                table: "TradeJournals",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ProfitAmount",
                table: "TradeJournals",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Notes",
                table: "TradeJournals",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AngelOneToken",
                table: "Symbols",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "CandlePattern",
                table: "Signals",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "VIXAverage",
                table: "RegimeLogs",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "EMAPercentage",
                table: "RegimeLogs",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(10,2)",
                oldPrecision: 10,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalProfitPoints",
                table: "PerformanceDaily",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "TotalLossPoints",
                table: "PerformanceDaily",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "NetProfitPoints",
                table: "PerformanceDaily",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AlterColumn<decimal>(
                name: "EMA50",
                table: "DailyData",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,4)",
                oldPrecision: 18,
                oldScale: 4);

            migrationBuilder.AddForeignKey(
                name: "FK_TradeJournals_Signals_SignalId",
                table: "TradeJournals",
                column: "SignalId",
                principalTable: "Signals",
                principalColumn: "Id");
        }
    }
}
