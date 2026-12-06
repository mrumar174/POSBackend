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

        public RegisterSessionService(ApplicationDbContext db, ICurrentUserService currentUser)
        {
            _db = db;
            _currentUser = currentUser;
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
            => await ProjectToDto(_db.RegisterSessions.AsNoTracking().Where(s => s.Id == id))
                .FirstOrDefaultAsync();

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

            // Mirror into CashTransactions so DailyCashClosing stays accurate
            var cashPmId = await _db.PaymentMethods
                .Where(m => m.Name.ToLower().Contains("cash"))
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

            return await BuildZReportAsync(session, session.ClosedAt ?? DateTime.Now);
        }

        private async Task<ZReportDto> BuildZReportAsync(RegisterSession session, DateTime endBoundary)
        {
            // Match sales explicitly linked to this shift, or unlinked sales created during the shift window
            var sales = await _db.Sales
                .AsNoTracking()
                .Include(s => s.PaymentMethod)
                .Include(s => s.SalePayments).ThenInclude(p => p.PaymentMethod)
                .Where(s => s.Status == SaleStatus.Completed &&
                            (s.RegisterSessionId == session.Id ||
                             (s.RegisterSessionId == null && s.AddedBy == session.UserId && s.AddedOn >= session.OpenedAt && s.AddedOn <= endBoundary)))
                .ToListAsync();

            decimal cashSalesNet = 0;
            var methodTotals = new Dictionary<string, (int count, decimal amount)>(StringComparer.OrdinalIgnoreCase);

            foreach (var sale in sales)
            {
                if (sale.SalePayments.Count > 0)
                {
                    foreach (var p in sale.SalePayments)
                    {
                        var name = p.PaymentMethod?.Name ?? "Other";
                        var netAmount = name.Contains("cash", StringComparison.OrdinalIgnoreCase)
                            ? Math.Max(0, p.Amount - sale.ChangeAmount)
                            : p.Amount;

                        if (name.Contains("cash", StringComparison.OrdinalIgnoreCase))
                            cashSalesNet += netAmount;

                        methodTotals.TryGetValue(name, out var cur);
                        methodTotals[name] = (cur.count + 1, cur.amount + netAmount);
                    }
                }
                else if (sale.PaidAmount > 0 && sale.PaymentMethod != null)
                {
                    var name = sale.PaymentMethod.Name;
                    var netAmount = name.Contains("cash", StringComparison.OrdinalIgnoreCase)
                        ? Math.Max(0, sale.PaidAmount - sale.ChangeAmount)
                        : sale.PaidAmount;

                    if (name.Contains("cash", StringComparison.OrdinalIgnoreCase))
                        cashSalesNet += netAmount;

                    methodTotals.TryGetValue(name, out var cur);
                    methodTotals[name] = (cur.count + 1, cur.amount + netAmount);
                }

                if (sale.DueAmount > 0)
                {
                    methodTotals.TryGetValue("Credit (Receivable)", out var cur);
                    methodTotals["Credit (Receivable)"] = (cur.count + 1, cur.amount + sale.DueAmount);
                }
            }

            var cashIn = session.Movements.Where(m => m.Type == Common.RegisterCashMovementType.CashIn).Sum(m => m.Amount);
            var cashOut = session.Movements.Where(m => m.Type == Common.RegisterCashMovementType.CashOut).Sum(m => m.Amount);
            var expectedCash = session.OpeningFloat + cashSalesNet + cashIn - cashOut;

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
                CashSalesNet = cashSalesNet,
                TotalCashIn = cashIn,
                TotalCashOut = cashOut,
                ExpectedCash = expectedCash,
                CountedCash = session.CountedCash,
                Variance = session.CountedCash.HasValue ? session.CountedCash.Value - expectedCash : null,
                SalesCount = sales.Count,
                SubTotal = sales.Sum(s => s.SubTotal),
                TotalDiscounts = sales.Sum(s => s.Discount),
                TotalTax = sales.Sum(s => s.Tax),
                NetSales = sales.Sum(s => s.GrandTotal),
                TotalPaid = sales.Sum(s => Math.Max(0, s.PaidAmount - s.ChangeAmount)),
                TotalCreditDue = sales.Sum(s => s.DueAmount),
                OpeningNotes = session.OpeningNotes,
                ClosingNotes = session.ClosingNotes,
                PaymentBreakdown = methodTotals
                    .Select(kv => new ZReportPaymentRowDto
                    {
                        PaymentMethodName = kv.Key,
                        TransactionCount = kv.Value.count,
                        Amount = kv.Value.amount
                    })
                    .OrderByDescending(r => r.Amount)
                    .ToList(),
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
