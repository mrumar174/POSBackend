using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace POS.Entities.Data.Migrations
{
    /// <summary>
    /// The three migrations before this one were written by hand and never updated the model
    /// snapshot, so the next generated migration would have created their tables again. This
    /// migration brings the snapshot up to date. The tables already exist, so the only change
    /// here is a repair of Customers.Name for databases where it is still nvarchar(max), which
    /// cannot be indexed. It does nothing when the column and index are already correct.
    /// </summary>
    public partial class SyncModelSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID(N'[Customers]') AND name = N'Name' AND max_length = -1)
    ALTER TABLE [Customers] ALTER COLUMN [Name] nvarchar(450) NOT NULL;");

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'[Customers]') AND name = N'IX_Customers_TenantId_Name')
    CREATE INDEX [IX_Customers_TenantId_Name] ON [Customers] ([TenantId], [Name]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the tables belong to the earlier migrations.
        }
    }
}
