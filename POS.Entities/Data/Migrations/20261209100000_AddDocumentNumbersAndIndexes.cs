using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace POS.Entities.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentNumbersAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentNumbers",
                columns: table => new
                {
                    ShopId = table.Column<int>(type: "int", nullable: false),
                    DocumentType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Prefix = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LastNumber = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentNumbers", x => new { x.ShopId, x.DocumentType, x.Prefix });
                });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransactions_ReferenceId",
                table: "StockTransactions",
                column: "ReferenceId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransactions_ShopId_ProductId_BatchId",
                table: "StockTransactions",
                columns: new[] { "ShopId", "ProductId", "BatchId" })
                .Annotation("SqlServer:Include", new[] { "QuantityIn", "QuantityOut", "TenantId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_ShopId_SaleDate",
                table: "Sales",
                columns: new[] { "ShopId", "SaleDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturns_ShopId_ReturnDate",
                table: "SaleReturns",
                columns: new[] { "ShopId", "ReturnDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_ShopId_PurchaseDate",
                table: "Purchases",
                columns: new[] { "ShopId", "PurchaseDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentNumbers");

            migrationBuilder.DropIndex(
                name: "IX_StockTransactions_ReferenceId",
                table: "StockTransactions");

            migrationBuilder.DropIndex(
                name: "IX_StockTransactions_ShopId_ProductId_BatchId",
                table: "StockTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Sales_ShopId_SaleDate",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturns_ShopId_ReturnDate",
                table: "SaleReturns");

            migrationBuilder.DropIndex(
                name: "IX_Purchases_ShopId_PurchaseDate",
                table: "Purchases");
        }
    }
}
