using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Migrations;
using POS.Entities.Catalog;
using POS.Entities.Common;
using POS.Entities.Customers;
using POS.Entities.Entities.Catalog;
using POS.Entities.Finance;
using POS.Entities.Identity;
using POS.Entities.Inventory;
using POS.Entities.Purchasing;
using POS.Entities.Sales;
using POS.Entities.Settings;
using POS.Entities.Tenancy;
using System.Reflection;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace POS.Entities.Data
{
    public class ApplicationDbContext : DbContext
    {
        private readonly ICurrentUserService _currentUser;
        private int CurrentTenantId => _currentUser.TenantId;
        private int? CurrentShopId => _currentUser.ShopId;

        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, ICurrentUserService currentUser)
            : base(options)
        {
            _currentUser = currentUser;
        }

        // Tenancy
        public DbSet<Tenant> Tenants => Set<Tenant>();
        public DbSet<Shop> Shops => Set<Shop>();
        public DbSet<UserShop> UserShops => Set<UserShop>();

        // Identity
        public DbSet<User> Users => Set<User>();
        public DbSet<Role> Roles => Set<Role>();
        public DbSet<Permission> Permissions => Set<Permission>();
        public DbSet<UserRole> UserRoles => Set<UserRole>();
        public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

        // Catalog
        public DbSet<Category> Categories => Set<Category>();
        public DbSet<Brand> Brands => Set<Brand>();
        public DbSet<Unit> Units => Set<Unit>();
        public DbSet<Product> Products => Set<Product>();
        public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
        public DbSet<ProductPack> ProductPacks => Set<ProductPack>();

        // Purchasing
        public DbSet<Supplier> Suppliers => Set<Supplier>();
        public DbSet<Purchase> Purchases => Set<Purchase>();
        public DbSet<PurchaseDetail> PurchaseDetails => Set<PurchaseDetail>();
        public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
        public DbSet<PurchaseReturnDetail> PurchaseReturnDetails => Set<PurchaseReturnDetail>();
        public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();

        // Customers & Credits
        public DbSet<Customer> Customers => Set<Customer>();
        public DbSet<CustomerCredit> CustomerCredits => Set<CustomerCredit>();

        // Sales
        public DbSet<Sale> Sales => Set<Sale>();
        public DbSet<SaleDetail> SaleDetails => Set<SaleDetail>();
        public DbSet<SalePayment> SalePayments => Set<SalePayment>();
        public DbSet<SaleReturn> SaleReturns => Set<SaleReturn>();
        public DbSet<SaleReturnDetail> SaleReturnDetails => Set<SaleReturnDetail>();

        // Inventory
        public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();
        public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
        public DbSet<StockAdjustmentDetail> StockAdjustmentDetails => Set<StockAdjustmentDetail>();

        // Finance
        public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
        public DbSet<Expense> Expenses => Set<Expense>();
        public DbSet<CashTransaction> CashTransactions => Set<CashTransaction>();

        // Who changed what. Written by SaveChanges; never edited (see ActivityRecorder).
        public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
        public DbSet<DailyCashClosing> DailyCashClosings => Set<DailyCashClosing>();
        public DbSet<RegisterSession> RegisterSessions => Set<RegisterSession>();
        public DbSet<RegisterCashMovement> RegisterCashMovements => Set<RegisterCashMovement>();

        // Settings
        public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
        public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();
        public DbSet<ProductBatch> ProductBatches => Set<ProductBatch>();
        public DbSet<DocumentNumber> DocumentNumbers => Set<DocumentNumber>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ProductBatch>(e =>
            {
                e.Property(x => x.BatchNo).HasMaxLength(50);
                e.HasOne(x => x.Product).WithMany(p => p.Batches)
                    .HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
                e.HasIndex(x => new { x.ShopId, x.ProductId, x.BatchNo, x.ExpiryDate }).IsUnique();
                e.HasIndex(x => x.ExpiryDate);
            });

            modelBuilder.Entity<StockTransaction>().HasOne(x => x.Batch).WithMany()
                .HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<PurchaseDetail>().HasOne(x => x.Batch).WithMany()
                .HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            modelBuilder.Entity<SaleDetail>().HasOne(x => x.Batch).WithMany()
                .HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            base.OnModelCreating(modelBuilder);

            // ---------------------------------------------------------------
            // 1. Decimal precision: money = (18,2), quantities = (18,3)
            //    (matches the DECIMAL(18,2)/DECIMAL(18,3) rule from the DB doc)
            // ---------------------------------------------------------------
            modelBuilder.Entity<DailyCashClosing>(b =>
            {
                b.Property(x => x.ClosingDate).HasColumnType("date");   // date-only; makes the unique index per calendar day
                b.Property(x => x.OpeningBalance).HasPrecision(18, 2);
                b.Property(x => x.TotalSales).HasPrecision(18, 2);
                b.Property(x => x.TotalExpenses).HasPrecision(18, 2);
                b.Property(x => x.TotalCashIn).HasPrecision(18, 2);
                b.Property(x => x.TotalCashOut).HasPrecision(18, 2);
                b.Property(x => x.ClosingBalance).HasPrecision(18, 2);
                b.Property(x => x.Remarks).HasMaxLength(500);

                b.HasIndex(x => new { x.ShopId, x.ClosingDate }).IsUnique();   // one closing per shop per day
            });
            var quantityProperties = new HashSet<string>
            {
                nameof(Product.MinimumStock),
                nameof(PurchaseDetail.Quantity),
                nameof(SaleDetail.Quantity),
                nameof(PurchaseReturnDetail.Quantity),
                nameof(SaleReturnDetail.Quantity),
                nameof(SaleDetail.PiecesPerPack),
                nameof(StockTransaction.QuantityIn),
                nameof(StockTransaction.QuantityOut),
                nameof(StockAdjustmentDetail.SystemQuantity),
                nameof(StockAdjustmentDetail.PhysicalQuantity),
                nameof(StockAdjustmentDetail.DifferenceQuantity),
            };

            foreach (var property in modelBuilder.Model.GetEntityTypes()
                         .SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
            {
                property.SetColumnType(quantityProperties.Contains(property.Name) ? "decimal(18,3)" : "decimal(18,2)");
            }

            // Averages of purchase prices need more than two decimals.
            modelBuilder.Entity<SaleDetail>().Property(x => x.UnitCost).HasColumnType("decimal(18,4)");
            modelBuilder.Entity<SaleReturnDetail>().Property(x => x.UnitCost).HasColumnType("decimal(18,4)");

            // ---------------------------------------------------------------
            // 2. Global query filters: Tenant isolation, Shop isolation, soft delete.
            //    Applied via reflection so every ITenantScoped/IShopScoped entity
            //    is covered automatically — nobody has to remember to add a new
            //    entity here.
            // ---------------------------------------------------------------
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                var clrType = entityType.ClrType;

                if (typeof(IShopScoped).IsAssignableFrom(clrType))
                {
                    typeof(ApplicationDbContext)
                        .GetMethod(nameof(ApplyShopFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                        .MakeGenericMethod(clrType)
                        .Invoke(this, new object[] { modelBuilder });
                }
                else if (typeof(ITenantScoped).IsAssignableFrom(clrType))
                {
                    typeof(ApplicationDbContext)
                        .GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                        .MakeGenericMethod(clrType)
                        .Invoke(this, new object[] { modelBuilder });
                }
                else if (typeof(AuditableEntity).IsAssignableFrom(clrType))
                {
                    // Not tenant/shop scoped (e.g. Permission) but still soft-deletable.
                    typeof(ApplicationDbContext)
                        .GetMethod(nameof(ApplyActiveFilter), BindingFlags.NonPublic | BindingFlags.Instance)!
                        .MakeGenericMethod(clrType)
                        .Invoke(this, new object[] { modelBuilder });
                }
            }

            // ---------------------------------------------------------------
            // 3. Composite keys for join tables
            // ---------------------------------------------------------------
            modelBuilder.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
            modelBuilder.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionId });
            modelBuilder.Entity<UserShop>().HasKey(x => new { x.UserId, x.ShopId });

            // --------------------------------------------------------------
            // 4. Unique indexes — moved from "global unique" (original single-shop
            //    script) to "unique per Tenant" (master data) or "unique per Shop"
            //    (per-branch documents like invoice numbers).
            // --------------------------------------------------------------
            modelBuilder.Entity<Tenant>().HasIndex(x => x.Slug).IsUnique();
            modelBuilder.Entity<Tenant>().HasIndex(x => x.Code).IsUnique();
            modelBuilder.Entity<Shop>().HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

            modelBuilder.Entity<Category>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<Brand>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<Unit>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<Unit>().HasIndex(x => new { x.TenantId, x.ShortName }).IsUnique();
            modelBuilder.Entity<PaymentMethod>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<ExpenseCategory>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<Role>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            modelBuilder.Entity<Permission>().HasIndex(x => x.Name).IsUnique(); // global — not tenant-scoped
            modelBuilder.Entity<User>().HasIndex(x => new { x.TenantId, x.UserName }).IsUnique();
            modelBuilder.Entity<Product>().HasIndex(x => new { x.TenantId, x.ProductCode }).IsUnique();
            modelBuilder.Entity<ProductBarcode>().HasIndex(x => new { x.TenantId, x.Barcode }).IsUnique();
            modelBuilder.Entity<ProductBarcode>().HasIndex(b => new { b.TenantId, b.Barcode }).IsUnique().HasFilter("[DeletedOn] IS NULL");
            modelBuilder.Entity<ProductPack>(b =>
            {
                b.Property(x => x.Name).HasMaxLength(50).IsRequired();
                b.Property(x => x.Barcode).HasMaxLength(50);
                b.HasOne(x => x.Product).WithMany(p => p.Packs).HasForeignKey(x => x.ProductId);
                b.HasIndex(x => new { x.TenantId, x.Barcode }).IsUnique().HasFilter("[Barcode] IS NOT NULL AND [DeletedOn] IS NULL");
            });
            
            modelBuilder.Entity<Customer>().HasIndex(x => new { x.TenantId, x.Name });
            modelBuilder.Entity<CustomerCredit>().HasIndex(x => new { x.ShopId, x.CreditNo }).IsUnique();

            modelBuilder.Entity<Purchase>().HasIndex(x => new { x.ShopId, x.InvoiceNo }).IsUnique();
            modelBuilder.Entity<Sale>().HasIndex(x => new { x.ShopId, x.InvoiceNo }).IsUnique();
            modelBuilder.Entity<Sale>().HasIndex(x => new { x.ShopId, x.RequestId }).IsUnique().HasFilter("[RequestId] IS NOT NULL");
            // Speed: the stock sum of a product, undoing the stock of one document, and lists by date.
            modelBuilder.Entity<StockTransaction>().HasIndex(x => new { x.ShopId, x.ProductId, x.BatchId })
                .IncludeProperties(x => new { x.QuantityIn, x.QuantityOut, x.TenantId, x.IsActive });
            modelBuilder.Entity<StockTransaction>().HasIndex(x => x.ReferenceId);
            modelBuilder.Entity<Sale>().HasIndex(x => new { x.ShopId, x.SaleDate });
            modelBuilder.Entity<SaleReturn>().HasIndex(x => new { x.ShopId, x.ReturnDate });
            modelBuilder.Entity<Purchase>().HasIndex(x => new { x.ShopId, x.PurchaseDate });

            modelBuilder.Entity<DocumentNumber>(b =>
            {
                b.HasKey(x => new { x.ShopId, x.DocumentType, x.Prefix });
                b.Property(x => x.DocumentType).HasMaxLength(30);
                b.Property(x => x.Prefix).HasMaxLength(50);
            });

            modelBuilder.Entity<PurchaseReturn>().HasIndex(x => new { x.ShopId, x.ReturnNo }).IsUnique();
            modelBuilder.Entity<SaleReturn>().HasIndex(x => new { x.ShopId, x.ReturnNo }).IsUnique();
            modelBuilder.Entity<StockAdjustment>().HasIndex(x => new { x.ShopId, x.AdjustmentNo }).IsUnique();
            modelBuilder.Entity<Expense>().HasIndex(x => new { x.ShopId, x.ExpenseNo }).IsUnique();
            modelBuilder.Entity<SupplierPayment>().HasIndex(x => new { x.ShopId, x.PaymentNo }).IsUnique();
            modelBuilder.Entity<CashTransaction>().HasIndex(x => new { x.ShopId, x.TransactionNo }).IsUnique();
            modelBuilder.Entity<DailyCashClosing>().HasIndex(x => new { x.ShopId, x.ClosingDate }).IsUnique();
            modelBuilder.Entity<RegisterSession>().HasIndex(x => new { x.ShopId, x.SessionNo }).IsUnique();
            modelBuilder.Entity<CashTransaction>().HasIndex(x => new { x.ShopId, x.TransactionDate });

            // ---------------------------------------------------------------
            // 5. Enum columns stored as readable strings (mirrors the original
            //    CHECK (TransactionType IN (...)) constraints).
            // ---------------------------------------------------------------
            modelBuilder.Entity<StockTransaction>()
                .Property(x => x.TransactionType)
                .HasConversion<string>()
                .HasMaxLength(30);

            modelBuilder.Entity<CashTransaction>()
                .Property(x => x.TransactionType)
                .HasConversion<string>()
                .HasMaxLength(30);

            modelBuilder.Entity<CustomerCredit>()
                .Property(x => x.Type)
                .HasConversion<string>()
                .HasMaxLength(20);

            modelBuilder.Entity<Purchase>()
                .Property(x => x.DiscountType)
                .HasConversion<string>()
                .HasMaxLength(20);

            modelBuilder.Entity<PurchaseDetail>()
                .Property(x => x.DiscountType)
                .HasConversion<string>()
                .HasMaxLength(20);

            modelBuilder.Entity<Sale>()
                .Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(20);

            modelBuilder.Entity<RegisterSession>()
                .Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(20);

            modelBuilder.Entity<RegisterCashMovement>()
                .Property(x => x.Type)
                .HasConversion<string>()
                .HasMaxLength(20);

            // ---------------------------------------------------------------
            // 6. No cascade deletes anywhere. We soft-delete (IsActive = false),
            //    so cascading physical deletes would fight that and SQL Server
            //    will also reject some of the multi-path cascade graphs here anyway.
            // ---------------------------------------------------------------
            // 7. Activity log: no links to other tables, so a deleted record never blocks it and it never blocks one.
            modelBuilder.Entity<ActivityLog>(b =>
            {
                b.Ignore(x => x.Source);
                b.Property(x => x.UserName).HasMaxLength(100);
                b.Property(x => x.Action).HasMaxLength(40).IsRequired();
                b.Property(x => x.Entity).HasMaxLength(60);
                b.Property(x => x.RecordId).HasMaxLength(40);
                b.Property(x => x.Record).HasMaxLength(200);
                b.Property(x => x.Summary).HasMaxLength(500);
                b.HasIndex(x => new { x.TenantId, x.Time });
                b.HasIndex(x => new { x.TenantId, x.UserId, x.Time });
                b.HasIndex(x => new { x.TenantId, x.Action, x.Time });
                b.HasQueryFilter(x => x.TenantId == CurrentTenantId);
            });

            foreach (var fk in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            {
                fk.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }

        private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder)
            where TEntity : class, ITenantScoped
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
                e.TenantId == CurrentTenantId &&
                EF.Property<bool>(e, nameof(AuditableEntity.IsActive)));
        }

        private void ApplyShopFilter<TEntity>(ModelBuilder modelBuilder)
            where TEntity : class, IShopScoped
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e =>
                e.TenantId == CurrentTenantId
                && (CurrentShopId == null || e.ShopId == CurrentShopId)
                && EF.Property<bool>(e, nameof(AuditableEntity.IsActive)));
        }

        private void ApplyActiveFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : class
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(e => EF.Property<bool>(e, nameof(AuditableEntity.IsActive)));
        }

        public override int SaveChanges()
        {
            var activity = ActivityRecorder.Collect(this, _currentUser);
            ApplyAuditAndTenantStamping();
            if (!activity.HasWork) return base.SaveChanges();
            if (!activity.NeedsKeys)
            {
                ActivityLogs.AddRange(activity.Finish());
                return base.SaveChanges();
            }

            // New rows get their ids on insert; their log entries follow in the same transaction.
            using var own = Database.CurrentTransaction == null && Database.IsRelational() ? Database.BeginTransaction() : null;
            var count = base.SaveChanges();
            ActivityLogs.AddRange(activity.Finish());
            base.SaveChanges();
            own?.Commit();
            return count;
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var activity = ActivityRecorder.Collect(this, _currentUser);
            ApplyAuditAndTenantStamping();
            if (!activity.HasWork) return await base.SaveChangesAsync(cancellationToken);
            if (!activity.NeedsKeys)
            {
                ActivityLogs.AddRange(activity.Finish());
                return await base.SaveChangesAsync(cancellationToken);
            }

            // New rows get their ids on insert; their log entries follow in the same transaction.
            await using var own = Database.CurrentTransaction == null && Database.IsRelational()
                ? await Database.BeginTransactionAsync(cancellationToken) : null;
            var count = await base.SaveChangesAsync(cancellationToken);
            ActivityLogs.AddRange(activity.Finish());
            await base.SaveChangesAsync(cancellationToken);
            if (own != null) await own.CommitAsync(cancellationToken);
            return count;
        }

        /// <summary>
        /// The only way entries leave the activity log: those older than the owner's setting. Runs straight in the
        /// database, past SaveChanges, which refuses to change the log.
        /// </summary>
        public async Task<int> DeleteActivityBeforeAsync(int tenantId, DateTime before, CancellationToken cancellationToken = default)
        {
            var old = ActivityLogs.IgnoreQueryFilters().Where(x => x.TenantId == tenantId && x.Time < before);
            if (Database.IsRelational()) return await old.ExecuteDeleteAsync(cancellationToken);

            // Test databases without SQL: remove them by hand, without the change tracker.
            var rows = await old.AsNoTracking().ToListAsync(cancellationToken);
            foreach (var row in rows) Entry(row).State = EntityState.Deleted;
            var count = await base.SaveChangesAsync(cancellationToken);
            return count;
        }

        /// <summary>
        /// Stamps audit fields and TenantId/ShopId from the current logged-in
        /// user (never from client input), and converts hard deletes into soft
        /// deletes (IsActive = false) per the "soft delete instead of physical
        /// delete" rule in the DB design doc.
        /// </summary>
        private void ApplyAuditAndTenantStamping()
        {
            var now = DateTime.Now;
            var userId = _currentUser.UserId;

            // Events added by a service (a login, a price given at the till).
            foreach (var log in ChangeTracker.Entries<ActivityLog>().Where(e => e.State == EntityState.Added).Select(e => e.Entity))
            {
                if (log.Time == default) log.Time = now;
                if (log.TenantId <= 0) log.TenantId = _currentUser.TenantId;
                log.ShopId ??= _currentUser.ShopId;
                log.UserId ??= userId;
            }

            foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        entry.Entity.AddedOn = now;
                        entry.Entity.AddedBy = userId;
                        entry.Entity.IsActive = true;

                        if (entry.Entity is ITenantScoped tenantScoped
                            && !IsAlreadyAssigned(entry, nameof(ITenantScoped.TenantId)))
                            tenantScoped.TenantId = _currentUser.TenantId;

                        if (entry.Entity is IShopScoped shopScoped
                            && !IsAlreadyAssigned(entry, nameof(IShopScoped.ShopId))
                            && _currentUser.ShopId.HasValue)
                            shopScoped.ShopId = _currentUser.ShopId.Value;
                        break;

                    case EntityState.Modified:
                        entry.Entity.UpdatedOn = now;
                        entry.Entity.UpdatedBy = userId;
                        break;

                    case EntityState.Deleted:
                        // Soft delete: never physically remove a row.
                        entry.State = EntityState.Modified;
                        entry.Entity.IsActive = false;
                        entry.Entity.DeletedOn = now;
                        entry.Entity.DeletedBy = userId;
                        break;
                }
            }
        }

        // True when the key already has a real value, or a temporary one that EF replaces with the
        // real id on insert (e.g. a Shop or User added through a brand-new Tenant object graph).
        // Reading the entity property would wrongly show 0 in that case.
        private static bool IsAlreadyAssigned(EntityEntry entry, string propertyName)
        {
            var property = entry.Property(propertyName);
            return property.IsTemporary || (property.CurrentValue is int value && value != 0);
        }
    }
}



// Add-Migration 001 -Project POS.Entities -StartupProject POS.Web -OutputDir Data\Migrations
// Update-Database -Project POS.Entities -StartupProject POS.Web