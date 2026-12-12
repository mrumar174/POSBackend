using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace POS.Entities.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductPacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PackId",
                table: "SaleReturnDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PiecesPerPack",
                table: "SaleReturnDetails",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 1m); // lines from before packs are single pieces

            migrationBuilder.AddColumn<int>(
                name: "PackId",
                table: "SaleDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PiecesPerPack",
                table: "SaleDetails",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 1m); // lines from before packs are single pieces

            migrationBuilder.AddColumn<int>(
                name: "PackId",
                table: "PurchaseReturnDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PiecesPerPack",
                table: "PurchaseReturnDetails",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 1m); // lines from before packs are single pieces

            migrationBuilder.AddColumn<int>(
                name: "PackId",
                table: "PurchaseDetails",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PiecesPerPack",
                table: "PurchaseDetails",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 1m); // lines from before packs are single pieces

            migrationBuilder.CreateTable(
                name: "ProductPacks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PiecesPerPack = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SalePrice = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    AddedBy = table.Column<int>(type: "int", nullable: true),
                    AddedOn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<int>(type: "int", nullable: true),
                    UpdatedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<int>(type: "int", nullable: true),
                    DeletedOn = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductPacks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductPacks_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SaleReturnDetails_PackId",
                table: "SaleReturnDetails",
                column: "PackId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDetails_PackId",
                table: "SaleDetails",
                column: "PackId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseReturnDetails_PackId",
                table: "PurchaseReturnDetails",
                column: "PackId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseDetails_PackId",
                table: "PurchaseDetails",
                column: "PackId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPacks_ProductId",
                table: "ProductPacks",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductPacks_TenantId_Barcode",
                table: "ProductPacks",
                columns: new[] { "TenantId", "Barcode" },
                unique: true,
                filter: "[Barcode] IS NOT NULL AND [DeletedOn] IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseDetails_ProductPacks_PackId",
                table: "PurchaseDetails",
                column: "PackId",
                principalTable: "ProductPacks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseReturnDetails_ProductPacks_PackId",
                table: "PurchaseReturnDetails",
                column: "PackId",
                principalTable: "ProductPacks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleDetails_ProductPacks_PackId",
                table: "SaleDetails",
                column: "PackId",
                principalTable: "ProductPacks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SaleReturnDetails_ProductPacks_PackId",
                table: "SaleReturnDetails",
                column: "PackId",
                principalTable: "ProductPacks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseDetails_ProductPacks_PackId",
                table: "PurchaseDetails");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseReturnDetails_ProductPacks_PackId",
                table: "PurchaseReturnDetails");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleDetails_ProductPacks_PackId",
                table: "SaleDetails");

            migrationBuilder.DropForeignKey(
                name: "FK_SaleReturnDetails_ProductPacks_PackId",
                table: "SaleReturnDetails");

            migrationBuilder.DropTable(
                name: "ProductPacks");

            migrationBuilder.DropIndex(
                name: "IX_SaleReturnDetails_PackId",
                table: "SaleReturnDetails");

            migrationBuilder.DropIndex(
                name: "IX_SaleDetails_PackId",
                table: "SaleDetails");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseReturnDetails_PackId",
                table: "PurchaseReturnDetails");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseDetails_PackId",
                table: "PurchaseDetails");

            migrationBuilder.DropColumn(
                name: "PackId",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "PiecesPerPack",
                table: "SaleReturnDetails");

            migrationBuilder.DropColumn(
                name: "PackId",
                table: "SaleDetails");

            migrationBuilder.DropColumn(
                name: "PiecesPerPack",
                table: "SaleDetails");

            migrationBuilder.DropColumn(
                name: "PackId",
                table: "PurchaseReturnDetails");

            migrationBuilder.DropColumn(
                name: "PiecesPerPack",
                table: "PurchaseReturnDetails");

            migrationBuilder.DropColumn(
                name: "PackId",
                table: "PurchaseDetails");

            migrationBuilder.DropColumn(
                name: "PiecesPerPack",
                table: "PurchaseDetails");
        }
    }
}
