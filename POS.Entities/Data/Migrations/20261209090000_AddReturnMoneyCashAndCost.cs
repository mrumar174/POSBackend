using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace POS.Entities.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReturnMoneyCashAndCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RegisterSessionId",
                table: "SupplierPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "Sales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "BalanceReduced",
                table: "SaleReturns",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DueReduced",
                table: "SaleReturns",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RefundAmount",
                table: "SaleReturns",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "RefundMethodId",
                table: "SaleReturns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegisterSessionId",
                table: "SaleReturns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BatchId",
                table: "SaleReturnDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDamaged",
                table: "SaleReturnDetails",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SaleDetailId",
                table: "SaleReturnDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "SaleReturnDetails",
                type: "decimal(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "SaleDetails",
                type: "decimal(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "IsCash",
                table: "PaymentMethods",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "RegisterSessionId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegisterSessionId",
                table: "CustomerCredits",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SaleReturnId",
                table: "CustomerCredits",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MaxDiscountPercent",
                table: "CompanySettings",
                type: "decimal(18,2)",
                nullable: true);

            // ---- Fill the new columns for what is already in the database ----

            // "Cash", "Petty cash"... but not the JazzCash wallet. It can be changed on the payment method screen.
            migrationBuilder.Sql(@"EXEC(N'
UPDATE PaymentMethods SET IsCash = 1
WHERE '' '' + LOWER(Name) + '' '' LIKE ''% cash %'' AND LOWER(Name) NOT LIKE ''%jazz%''');");

            // The real cost of old sales was never saved, so today's purchase price is the best estimate.
            migrationBuilder.Sql(@"EXEC(N'
UPDATE d SET UnitCost = p.PurchasePrice FROM SaleDetails d INNER JOIN Products p ON p.Id = d.ProductId');");
            migrationBuilder.Sql(@"EXEC(N'
UPDATE d SET UnitCost = p.PurchasePrice FROM SaleReturnDetails d INNER JOIN Products p ON p.Id = d.ProductId');");

            // Old returns never touched a balance, so they count as fully refunded. How is not known (no method).
            migrationBuilder.Sql(@"EXEC(N'UPDATE SaleReturns SET RefundAmount = GrandTotal');");

            // Stock rows of adjustments were saved before their adjustment had an id, so they could not be undone later.
            migrationBuilder.Sql(@"EXEC(N'
UPDATE t SET ReferenceId = a.Id
FROM StockTransactions t
INNER JOIN StockAdjustments a ON a.ShopId = t.ShopId AND t.Remarks LIKE ''Adjustment '' + a.AdjustmentNo + '':%''
WHERE t.ReferenceType = ''StockAdjustment'' AND t.ReferenceId = 0');");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierPayments_RegisterSessionId",
                table: "SupplierPayments",
                column: "RegisterSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_Sales_ShopId_RequestId",
                table: "Sales",
                columns: new[] { "ShopId", "RequestId" },
                unique: true,
                filter: "[RequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_RefundMethodId",
                table: "SaleReturns",
                column: "RefundMethodId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_RegisterSessionId",
                table: "SaleReturns",
                column: "RegisterSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturnDetails_BatchId",
                table: "SaleReturnDetails",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturnDetails_SaleDetailId",
                table: "SaleReturnDetails",
                column: "SaleDetailId");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_RegisterSessionId",
                table: "Expenses",
                column: "RegisterSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredits_RegisterSessionId",
                table: "CustomerCredits",
                column: "RegisterSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCredits_SaleReturnId",
                table: "CustomerCredits",
                column: "SaleReturnId");

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCredits_RegisterSessions_RegisterSessionId",
                table: "CustomerCredits",
                column: "RegisterSessionId",
                principalTable: "RegisterSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCredits_SaleReturns_SaleReturnId",
                table: "CustomerCredits",
                column: "SaleReturnId",
                principalTable: "SaleReturns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_RegisterSessions_RegisterSessionId",
                table: "Expenses",
                column: "RegisterSessionId",
                principalTable: "RegisterSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturnDetails_ProductBatches_BatchId",
                table: "SaleReturnDetails",
                column: "BatchId",
                principalTable: "ProductBatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturnDetails_SaleDetails_SaleDetailId",
                table: "SaleReturnDetails",
                column: "SaleDetailId",
                principalTable: "SaleDetails",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturns_PaymentMethods_RefundMethodId",
                table: "SaleReturns",
                column: "RefundMethodId",
                principalTable: "PaymentMethods",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturns_RegisterSessions_RegisterSessionId",
                table: "SaleReturns",
                column: "RegisterSessionId",
                principalTable: "RegisterSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierPayments_RegisterSessions_RegisterSessionId",
                table: "SupplierPayments",
                column: "RegisterSessionId",
                principalTable: "RegisterSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCredits_RegisterSessions_RegisterSessionId",
                table: "CustomerCredits");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCredits_SaleReturns_SaleReturnId",
                table: "CustomerCredits");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_RegisterSessions_RegisterSessionId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturnDetails_ProductBatches_BatchId",
                table: "SaleReturnDetails");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturnDetails_SaleDetails_SaleDetailId",
                table: "SaleReturnDetails");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturns_PaymentMethods_RefundMethodId",
                table: "SaleReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturns_RegisterSessions_RegisterSessionId",
                table: "SaleReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierPayments_RegisterSessions_RegisterSessionId",
                table: "SupplierPayments");

            migrationBuilder.DropIndex(
                name: "IX_SupplierPayments_RegisterSessionId",
                table: "SupplierPayments");

            migrationBuilder.DropIndex(
                name: "IX_Sales_ShopId_RequestId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_RefundMethodId",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_RegisterSessionId",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturnDetails_BatchId",
                table: "SaleReturnDetails");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturnDetails_SaleDetailId",
                table: "SaleReturnDetails");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_RegisterSessionId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCredits_RegisterSessionId",
                table: "CustomerCredits");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCredits_SaleReturnId",
                table: "CustomerCredits");

            migrationBuilder.DropColumn(
                name: "RegisterSessionId",
                table: "SupplierPayments");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "BalanceReduced",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "DueReduced",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "RefundAmount",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "RefundMethodId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "RegisterSessionId",
                table: "SaleReturns");

            migrationBuilder.DropColumn(
                name: "BatchId",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "IsDamaged",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "SaleDetailId",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "SaleDetails");

            migrationBuilder.DropColumn(
                name: "IsCash",
                table: "PaymentMethods");

            migrationBuilder.DropColumn(
                name: "RegisterSessionId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "RegisterSessionId",
                table: "CustomerCredits");

            migrationBuilder.DropColumn(
                name: "SaleReturnId",
                table: "CustomerCredits");

            migrationBuilder.DropColumn(
                name: "MaxDiscountPercent",
                table: "CompanySettings");
        }
    }
}
