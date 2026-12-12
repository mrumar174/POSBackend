using Microsoft.EntityFrameworkCore;
using POS.DTOs.Finance;
using POS.Entities.Common;
using POS.Entities.Data;
using POS.Entities.Finance;
using POS.Entities.IServices.Finance;

namespace POS.Entities.Services.Finance
{
    public class RegisterSessionService : IRegisterSessionService
    {
        private readonly ApplicationDbContext _db;
        private readonly ICurrentUserService _currentUser;
        private readonly ICashSummaryService _cash;

        public RegisterSessionService(ApplicationDbContext db, ICurrentUserService currentUser, ICashSummaryService cash)
        {
            _db = db;
            _currentUser = currentUser;
            _cash = cash;
        }

        private IQueryable<RegisterSessionDto> ProjectToDto(IQueryable<RegisterSession> query) =>
            query
                .Include(s => s.User)
                .Include(s => s.Movements).ThenInclude(m => m.PerformedByUser)
                .Select(s => new RegisterSessionDto
                {
                    Id = s.Id,
                    SessionNo = s.SessionNo,
                    UserId = s.UserId,
                    CashierName = s.User != null ? s.User.FullName : "Cashier",
                    RegisterName = s.RegisterName,
                    Status = s.Status == Common.RegisterSessionStatus.Closed
                        ? DTOs.Finance.RegisterSessionStatus.Closed
                        : DTOs.Finance.RegisterSessionStatus.Open,
                    OpenedAt = s.OpenedAt,
                    OpeningFloat = s.OpeningFloat,
                    ClosedAt = s.ClosedAt,
                    ExpectedCash = s.ExpectedCash,
                    CountedCash = s.CountedCash,
                    Variance = s.Variance,
                    TotalSalesCount = s.TotalSalesCount,
                    TotalGrossSales = s.TotalGrossSales,
                    TotalDiscounts = s.TotalDiscounts,
                    TotalTax = s.TotalTax,
                    TotalCashIn = s.TotalCashIn,
                    TotalCashOut = s.TotalCashOut,
                    OpeningNotes = s.OpeningNotes,
                    ClosingNotes = s.ClosingNotes,
                    Movements = s.Movements
                        .OrderByDescending(m => m.TransactionDate)
                        .Select(m => new RegisterCashMovementDto
                        {
                            Id = m.Id,
                            RegisterSessionId = m.RegisterSessionId,
                            Type = m.Type == Common.RegisterCashMovementType.CashOut
                                ? DTOs.Finance.RegisterCashMovementType.CashOut
                                : DTOs.Finance.RegisterCashMovementType.CashIn,
                            TypeName = m.Type == Common.RegisterCashMovementType.CashOut ? "Cash Out" : "Cash In",
                            Amount = m.Amount,
                            Reason = m.Reason,
                            TransactionDate = m.TransactionDate,
                            PerformedByName = m.PerformedByUser != null ? m.PerformedByUser.FullName : null
                        }).ToList()
                });

        public async Task<List<RegisterSessionDto>> GetAllAsync(DateTime? fromDate, DateTime? toDate)
        {
            var q = _db.RegisterSessions.AsNoTracking();
            if (!_currentUser.HasPermission(ManagePermission))
                q = q.Where(s => s.UserId == _currentUser.UserId);
            if (fromDate.HasValue)
                q = q.Where(s => s.OpenedAt >= fromDate.Value.Date);
            if (toDate.HasValue)
                q = q.Where(s => s.OpenedAt < toDate.Value.Date.AddDays(1));

            return await ProjectToDto(q)
                .OrderByDescending(s => s.OpenedAt)
                .ThenByDescending(s => s.Id)
                .ToListAsync();
        }

        public async Task<RegisterSessionDto?> GetCurrentAsync()
        {
            var userId = _currentUser.UserId;
            var q = _db.RegisterSessions.AsNoTracking()
                .Where(s => s.Status == Common.RegisterSessionStatus.Open);

            if (userId.HasValue)
            {
                var own = await ProjectToDto(q.Where(s => s.UserId == userId.Value))
                    .OrderByDescending(s => s.OpenedAt)
                    .FirstOrDefaultAsync();
                if (own != null) return own;
            }

            return await ProjectToDto(q)
                .OrderByDescending(s => s.OpenedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<RegisterSessionDto?> GetByIdAsync(int id)
        {
            var session = await ProjectToDto(_db.RegisterSessions.AsNoTracking().Where(s => s.Id == id))
                .FirstOrDefaultAsync();

            if (session != null) EnsureOwnShiftOrManager(session.UserId);
            return session;
        }

        private const string ManagePermission = "Register.Manage";

        private void EnsureOwnShiftOrManager(int shiftUserId)
        {
            if (shiftUserId != _currentUser.UserId && !_currentUser.HasPermission(ManagePermission))
                throw new UnauthorizedAccessException("This shift belongs to another cashier.");
        }

        public async Task<RegisterSessionDto> OpenAsync(OpenRegisterSessionDto dto)
        {
            if (dto.OpeningFloat < 0)
                throw new InvalidOperationException("Opening float cannot be negative.");

            var shopId = _currentUser.ShopId ?? throw new InvalidOperationException("No shop selected.");
            var userId = _currentUser.UserId ?? throw new InvalidOperationException("User not authenticated.");

            var existingOpen = await _db.RegisterSessions
                .Where(s => s.UserId == userId && s.Status == Common.RegisterSessionStatus.Open)
                .Select(s => s.SessionNo)
                .FirstOrDefaultAsync();

            if (existingOpen != null)
                throw new InvalidOperationException($"You already have an open shift ({existingOpen}). Please close it before opening a new one.");

            var sessionNo = await GenerateNextSessionNoAsync(shopId);

            var session = new RegisterSession
            {
                SessionNo = sessionNo,
                UserId = userId,
                RegisterName = string.IsNullOrWhiteSpace(dto.RegisterName) ? "Main Register" : dto.RegisterName.Trim(),
                Status = Common.RegisterSessionStatus.Open,
                OpenedAt = DateTime.Now,
                OpeningFloat = dto.OpeningFloat,
                OpeningNotes = string.IsNullOrWhiteSpace(dto.OpeningNotes) ? null : dto.OpeningNotes.Trim()
            };

            _db.RegisterSessions.Add(session);
            await _db.SaveChangesAsync();

            return await GetByIdAsync(session.Id) ?? throw new InvalidOperationException("Shift opened but failed to reload.");
        }

        public async Task<RegisterCashMovementDto> AddMovementAsync(int sessionId, CreateRegisterCashMovementDto dto)
        {
            if (dto.Amount <= 0)
                throw new InvalidOperationException("Amount must be greater than zero.");
            if (string.IsNullOrWhiteSpace(dto.Reason))
                throw new InvalidOperationException("Please enter a reason for this cash movement.");

            var session = await _db.RegisterSessions.FirstOrDefaultAsync(s => s.Id == sessionId)
                ?? throw new KeyNotFoundException($"Register session {sessionId} not found.");

            EnsureOwnShiftOrManager(session.UserId);

            if (session.Status != Common.RegisterSessionStatus.Open)
                throw new InvalidOperationException("Cannot add cash movements to a closed shift.");

            var isOut = dto.Type == DTOs.Finance.RegisterCashMovementType.CashOut;
            var movement = new RegisterCashMovement
            {
                RegisterSessionId = session.Id,
                Type = isOut ? Common.RegisterCashMovementType.CashOut : Common.RegisterCashMovementType.CashIn,
                Amount = dto.Amount,
                Reason = dto.Reason.Trim(),
                TransactionDate = DateTime.Now,
                PerformedByUserId = _currentUser.UserId
            };

            _db.RegisterCashMovements.Add(movement);

            if (isOut) session.TotalCashOut += dto.Amount;
            else session.TotalCashIn += dto.Amount;

            // Keep the cash ledger complete
            var cashPmId = await _db.PaymentMethods
                .Where(m => m.IsCash)
                .Select(m => (int?)m.Id)
                .FirstOrDefaultAsync();

            if (cashPmId.HasValue)
            {
                var txNo = await GenerateNextCashTxNoAsync(session.ShopId);
                _db.CashTransactions.Add(new CashTransaction
                {
                    TransactionNo = txNo,
                    TransactionDate = movement.TransactionDate,
                    TransactionType = isOut ? CashTransactionType.CASH_OUT : CashTransactionType.CASH_IN,
                    ReferenceId = session.Id,
                    ReferenceNo = session.SessionNo,
                    PaymentMethodId = cashPmId.Value,
                    AmountIn = isOut ? 0 : dto.Amount,
                    AmountOut = isOut ? dto.Amount : 0,
                    Remarks = $"Shift {session.SessionNo}: {movement.Reason}"
                });
            }

            await _db.SaveChangesAsync();

            var userName = _currentUser.UserId.HasValue
                ? await _db.Users.Where(u => u.Id == _currentUser.UserId.Value).Select(u => u.FullName).FirstOrDefaultAsync()
                : null;

            return new RegisterCashMovementDto
            {
                Id = movement.Id,
                RegisterSessionId = movement.RegisterSessionId,
                Type = dto.Type,
                TypeName = isOut ? "Cash Out" : "Cash In",
                Amount = movement.Amount,
                Reason = movement.Reason,
                TransactionDate = movement.TransactionDate,
                PerformedByName = userName
            };
        }

        public async Task<ZReportDto> CloseAsync(int sessionId, CloseRegisterSessionDto dto)
        {
            if (dto.CountedCash < 0)
                throw new InvalidOperationException("Counted cash cannot be negative.");

            var session = await _db.RegisterSessions
                .Include(s => s.User)
                .Include(s => s.Movements).ThenInclude(m => m.PerformedByUser)
                .FirstOrDefaultAsync(s => s.Id == sessionId)
                ?? throw new KeyNotFoundException($"Register session {sessionId} not found.");

            EnsureOwnShiftOrManager(session.UserId);

            if (session.Status == Common.RegisterSessionStatus.Closed)
                throw new InvalidOperationException("This shift is already closed.");

            var now = DateTime.Now;
            var z = await BuildZReportAsync(session, now);

            session.Status = Common.RegisterSessionStatus.Closed;
            session.ClosedAt = now;
            session.ClosedByUserId = _currentUser.UserId;
            session.ExpectedCash = z.ExpectedCash;
            session.CountedCash = dto.CountedCash;
            session.Variance = dto.CountedCash - z.ExpectedCash;
            session.TotalSalesCount = z.SalesCount;
            session.TotalGrossSales = z.NetSales;
            session.TotalDiscounts = z.TotalDiscounts;
            session.TotalTax = z.TotalTax;
            session.TotalCashIn = z.TotalCashIn;
            session.TotalCashOut = z.TotalCashOut;
            session.ClosingNotes = string.IsNullOrWhiteSpace(dto.ClosingNotes) ? null : dto.ClosingNotes.Trim();

            await _db.SaveChangesAsync();

            z.Status = DTOs.Finance.RegisterSessionStatus.Closed;
            z.ClosedAt = session.ClosedAt;
            z.CountedCash = session.CountedCash;
            z.Variance = session.Variance;
            z.ClosingNotes = session.ClosingNotes;
            return z;
        }

        public async Task<ZReportDto> GetZReportAsync(int sessionId)
        {
            var session = await _db.RegisterSessions
                .AsNoTracking()
                .Include(s => s.User)
                .Include(s => s.Movements).ThenInclude(m => m.PerformedByUser)
                .FirstOrDefaultAsync(s => s.Id == sessionId)
                ?? throw new KeyNotFoundException($"Register session {sessionId} not found.");

            EnsureOwnShiftOrManager(session.UserId);

            return await BuildZReportAsync(session, session.ClosedAt ?? DateTime.Now);
        }

        private async Task<ZReportDto> BuildZReportAsync(RegisterSession session, DateTime endBoundary)
        {
            var sales = await CashSummaryService.ShiftSales(_db, session, endBoundary).AsNoTracking().ToListAsync();
            var cash = await _cash.ForShiftAsync(session, endBoundary);
            var returnsTotal = await _db.SaleReturns.Where(r => r.RegisterSessionId == session.Id).SumAsync(r => r.GrandTotal);

            // A closed shift keeps the figure the cashier was measured against.
            var expectedCash = session.Status == Common.RegisterSessionStatus.Closed
                ? session.ExpectedCash
                : session.OpeningFloat + cash.CashIn - cash.CashOut;

            var methodNames = await _db.PaymentMethods.IgnoreQueryFilters()
                .Where(m => m.TenantId == _currentUser.TenantId)
                .ToDictionaryAsync(m => m.Id, m => m.Name);
            var breakdown = cash.PaidAtSale
                .Select(p => new ZReportPaymentRowDto
                {
                    PaymentMethodName = methodNames.GetValueOrDefault(p.Key, "Other"),
                    TransactionCount = p.Value.Count,
                    Amount = p.Value.Amount
                })
                .OrderByDescending(r => r.Amount)
                .ToList();

            var totalPaid = breakdown.Sum(r => r.Amount);
            var netSales = sales.Sum(s => s.GrandTotal);
            var creditDue = Math.Max(0, netSales - totalPaid); // what was left unpaid when the sales were made
            if (creditDue > 0)
                breakdown.Add(new ZReportPaymentRowDto
                {
                    PaymentMethodName = "Credit (Receivable)",
                    TransactionCount = sales.Count(s => s.DueAmount > 0),
                    Amount = creditDue
                });

            return new ZReportDto
            {
                SessionId = session.Id,
                SessionNo = session.SessionNo,
                RegisterName = session.RegisterName,
                CashierName = session.User?.FullName ?? "Cashier",
                Status = session.Status == Common.RegisterSessionStatus.Closed
                    ? DTOs.Finance.RegisterSessionStatus.Closed
                    : DTOs.Finance.RegisterSessionStatus.Open,
                OpenedAt = session.OpenedAt,
                ClosedAt = session.ClosedAt,
                OpeningFloat = session.OpeningFloat,
                CashSalesNet = cash.CashSales,
                CustomerPayments = cash.CustomerPayments,
                CashRefunds = cash.Refunds,
                CashExpenses = cash.Expenses,
                SupplierPayments = cash.SupplierPayments,
                TotalCashIn = cash.ManualIn,
                TotalCashOut = cash.ManualOut,
                ExpectedCash = expectedCash,
                CountedCash = session.CountedCash,
                Variance = session.CountedCash.HasValue ? session.CountedCash.Value - expectedCash : null,
                SalesCount = sales.Count,
                SubTotal = sales.Sum(s => s.SubTotal),
                TotalDiscounts = sales.Sum(s => s.Discount),
                TotalTax = sales.Sum(s => s.Tax),
                NetSales = netSales,
                TotalReturns = returnsTotal,
                TotalPaid = totalPaid,
                TotalCreditDue = creditDue,
                OpeningNotes = session.OpeningNotes,
                ClosingNotes = session.ClosingNotes,
                PaymentBreakdown = breakdown,
                Movements = session.Movements
                    .OrderByDescending(m => m.TransactionDate)
                    .Select(m => new RegisterCashMovementDto
                    {
                        Id = m.Id,
                        RegisterSessionId = m.RegisterSessionId,
                        Type = m.Type == Common.RegisterCashMovementType.CashOut
                            ? DTOs.Finance.RegisterCashMovementType.CashOut
                            : DTOs.Finance.RegisterCashMovementType.CashIn,
                        TypeName = m.Type == Common.RegisterCashMovementType.CashOut ? "Cash Out" : "Cash In",
                        Amount = m.Amount,
                        Reason = m.Reason,
                        TransactionDate = m.TransactionDate,
                        PerformedByName = m.PerformedByUser?.FullName
                    })
                    .ToList()
            };
        }

        private async Task<string> GenerateNextSessionNoAsync(int shopId)
        {
            var latest = await _db.RegisterSessions
                .IgnoreQueryFilters()
                .Where(s => s.ShopId == shopId && s.SessionNo.StartsWith("REG-"))
                .OrderByDescending(s => s.Id)
                .Select(s => s.SessionNo)
                .FirstOrDefaultAsync();

            var nextNum = 1;
            if (latest != null && latest.Length > 4 && int.TryParse(latest.Substring(4), out var num))
                nextNum = num + 1;

            return $"REG-{nextNum:D5}";
        }

        private async Task<string> GenerateNextCashTxNoAsync(int shopId)
        {
            var latest = await _db.CashTransactions
                .IgnoreQueryFilters()
                .Where(c => c.ShopId == shopId && c.TransactionNo.StartsWith("CSH-"))
                .OrderByDescending(c => c.Id)
                .Select(c => c.TransactionNo)
                .FirstOrDefaultAsync();

            var nextNum = 1;
            if (latest != null && latest.Length > 4 && int.TryParse(latest.Substring(4), out var num))
                nextNum = num + 1;

            return $"CSH-{nextNum:D5}";
        }
    }
}
