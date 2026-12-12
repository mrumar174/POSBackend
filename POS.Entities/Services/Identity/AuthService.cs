using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using POS.DTOs.Auth;
using POS.DTOs.Common;
using POS.DTOs.Identity;
using POS.DTOs.Tenancy;
using POS.Entities.Data;
using POS.Entities.Identity;
using POS.Entities.IServices.Identity;
using POS.Entities.Entities.Tenancy;
using POS.Entities.Tenancy;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ActivityLog = POS.Entities.Common.ActivityLog;
using ActivityActions = POS.Entities.Common.ActivityActions;

namespace POS.Entities.Services.Identity
{
    public class AuthService : IAuthService
    {
        private readonly ApplicationDbContext _db;
        private readonly IMapper _mapper;
        private readonly IConfiguration _config;

        private readonly ITenantService _tenantService;

        public AuthService(ApplicationDbContext db, IMapper mapper, IConfiguration config, ITenantService tenantService)
        {
            _tenantService = tenantService;
            _db = db;
            _mapper = mapper;
            _config = config;
        }

        /// <summary>Logs every login and every failed one in the activity log of the tenant (never the password).</summary>
        public async Task<AuthResponseDto> LoginAsync(LoginDto dto)
        {
            AuthResponseDto result;
            try
            {
                result = await LoginCoreAsync(dto);
            }
            catch (UnauthorizedAccessException ex)
            {
                await LogLoginAsync(dto, null, ActivityActions.LoginFailed, $"Login failed for '{dto.UserName}': {ex.Message}");
                throw;
            }

            await LogLoginAsync(dto, result, ActivityActions.Login, $"'{result.User?.UserName}' logged in");
            return result;
        }

        private async Task LogLoginAsync(LoginDto dto, AuthResponseDto? result, string action, string summary)
        {
            try
            {
                // Only for a tenant that exists, so guessing numbers does not fill the log.
                if (!await _db.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == dto.TenantId)) return;

                var userName = (dto.UserName ?? "").Trim();
                var userId = result?.User?.Id ?? await _db.Users.IgnoreQueryFilters()
                    .Where(u => u.TenantId == dto.TenantId && u.UserName.ToLower() == userName.ToLower())
                    .Select(u => (int?)u.Id).FirstOrDefaultAsync();

                _db.ActivityLogs.Add(new ActivityLog
                {
                    TenantId = dto.TenantId,
                    ShopId = result?.ShopId ?? dto.ShopId,
                    UserId = userId,
                    UserName = userName.Length > 100 ? userName[..100] : userName,
                    Action = action,
                    Entity = nameof(User),
                    RecordId = userId?.ToString(),
                    Record = userName.Length > 200 ? userName[..200] : userName,
                    Summary = summary.Length > 500 ? summary[..499] + "…" : summary
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception)
            {
                // The log must never stop someone from logging in, nor hide why their login failed.
            }
        }

        private async Task<AuthResponseDto> LoginCoreAsync(LoginDto dto)
        {
            var user = await _db.Users
                .IgnoreQueryFilters()
                .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
                .Include(u => u.UserShops).ThenInclude(us => us.Shop)
                .FirstOrDefaultAsync(u =>
                    u.TenantId == dto.TenantId &&
                    u.UserName.ToLower() == dto.UserName.ToLower() &&
                    u.IsActive &&
                    _db.Tenants.IgnoreQueryFilters()
                        .Any(t => t.Id == u.TenantId && t.IsActive));

            if (user is null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
                throw new UnauthorizedAccessException("Invalid username or password.");

            // ── Subscription checks ──────────────────────────────────────────────
            var tenant = await _db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == user.TenantId);   // ← declares `tenant`

            // SubscriptionStatus: Trial = 1, Active = 2, PastDue = 3, Suspended = 4, Cancelled = 5.
            // Compared as numbers because the entity and the DTO each have their own enum with this name.
            const int statusTrial = 1, statusSuspended = 4, statusCancelled = 5;
            var statusValue = (int)tenant.SubscriptionStatus;

            if (statusValue == statusSuspended)
                throw new UnauthorizedAccessException("Your account has been suspended. Please contact support.");

            if (statusValue == statusCancelled)
                throw new UnauthorizedAccessException("Your subscription has been cancelled. Please contact support to reactivate.");

            var isTrial = statusValue == statusTrial;
            int? daysRemaining = null;
            DateTime? tokenCutoffUtc = null;

            if (tenant.SubscriptionEndDate.HasValue)
            {
                var endDate = tenant.SubscriptionEndDate.Value.Date;
                var days = (endDate - DateTime.Today).Days;

                if (days < 0)
                    throw new UnauthorizedAccessException(isTrial
                        ? $"Your free trial ended on {endDate:dd MMM yyyy}. Please contact support to activate your subscription."
                        : $"Your subscription expired on {endDate:dd MMM yyyy}. Please contact support to renew.");

                daysRemaining = days;
                tokenCutoffUtc = endDate.AddDays(1).ToUniversalTime();   // token dies when the last day ends
            }
            // ─────────────────────────────────────────────────────────────────────

            var activeShops = user.UserShops
                .Where(us => us.Shop != null && us.Shop.IsActive && us.Shop.TenantId == user.TenantId)
                .OrderByDescending(us => us.IsDefault)
                .ToList();

            if (!activeShops.Any())
                throw new UnauthorizedAccessException("This user is not assigned to any active shop.");

            int shopId;
            if (dto.ShopId.HasValue)
            {
                if (!activeShops.Any(us => us.ShopId == dto.ShopId.Value))
                    throw new UnauthorizedAccessException("You do not have access to the requested shop.");
                shopId = dto.ShopId.Value;
            }
            else
            {
                shopId = activeShops.First().ShopId;
            }

            var roles = user.UserRoles
                .Select(ur => ur.Role)
                // Query filters are off here, so never honour a role that belongs to another tenant.
                .Where(r => r != null && r.IsActive && r.TenantId == user.TenantId)
                .ToList();

            var permissions = roles
                .SelectMany(r => r.RolePermissions
                    .Where(rp => rp.Permission != null && rp.Permission.IsActive)
                    .Select(rp => rp.Permission.Name))
                .Distinct()
                .ToList();

            var (token, expiresAtUtc) = GenerateToken(
                user.Id, dto.TenantId, shopId, user.UserName,
                roles.Select(r => r.Name), permissions, tokenCutoffUtc);

            return new AuthResponseDto
            {
                Token = token,
                ExpiresAtUtc = expiresAtUtc,
                TenantId = dto.TenantId,
                ShopId = shopId,
                User = _mapper.Map<UserDto>(user),
                SubscriptionEndDate = tenant.SubscriptionEndDate,
                SubscriptionDaysRemaining = daysRemaining,
                IsTrial = isTrial
            };
        }
        private (string token, DateTime expiresAtUtc) GenerateToken(
    int userId, int tenantId, int shopId, string userName,
    IEnumerable<string> roles, IEnumerable<string> permissions,
    DateTime? maxExpiryUtc = null)
        {
            var jwtKey = _config["Jwt:Key"]
                ?? throw new InvalidOperationException("Jwt:Key is missing from appsettings.json.");
            var issuer = _config["Jwt:Issuer"];
            var audience = _config["Jwt:Audience"];
            var expiryMinutes = _config.GetValue<int?>("Jwt:ExpiryMinutes") ?? 480;

            var claims = new List<Claim>
    {
        new(JwtRegisteredClaimNames.Sub, userId.ToString()),
        new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        new(ClaimTypes.Name, userName),
        new("tenant_id", tenantId.ToString()),
        new("shop_id", shopId.ToString()),
    };

            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
            claims.AddRange(permissions.Select(p => new Claim("permission", p)));

            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

            var expiresAtUtc = DateTime.UtcNow.AddMinutes(expiryMinutes);
            if (maxExpiryUtc.HasValue && maxExpiryUtc.Value < expiresAtUtc)
                expiresAtUtc = maxExpiryUtc.Value;

            var token = new JwtSecurityToken(
                issuer: issuer,
                audience: audience,
                claims: claims,
                expires: expiresAtUtc,
                signingCredentials: credentials);

            return (new JwtSecurityTokenHandler().WriteToken(token), expiresAtUtc);
        }
        public async Task<AuthResponseDto> SignupAsync(TenantSignupDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.AdminUserName) || string.IsNullOrWhiteSpace(dto.AdminPassword))
                throw new InvalidOperationException("An admin username and password are required.");

            // Same path as a tenant created by the platform owner, so the new owner gets an
            // Admin role and the trial has an end date.
            var tenant = await _tenantService.CreateAsync(new CreateTenantDto
            {
                BusinessName = dto.BusinessName,
                OwnerName = dto.OwnerName,
                ContactNo = dto.ContactNo,
                Email = dto.Email,
                Address = dto.Address,
                City = dto.City,
                MainShopName = dto.MainShopName,
                Logo = dto.Logo,
                AdminUserName = dto.AdminUserName,
                AdminFullName = dto.AdminFullName,
                AdminPassword = dto.AdminPassword,
                IsTrial = true
            });

            // Log the new admin straight in — no separate login call needed after signup.
            return await LoginAsync(new LoginDto
            {
                TenantId = tenant.Id,
                UserName = dto.AdminUserName,
                Password = dto.AdminPassword
            });
        }
    }
}