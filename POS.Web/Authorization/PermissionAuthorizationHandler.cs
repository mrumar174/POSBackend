using Microsoft.AspNetCore.Authorization;

namespace POS.Web.Authorization
{
    public class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context, PermissionRequirement requirement)
        {
            // "A|B" means A or B, see RequirePermissionAttribute.
            var anyOf = requirement.Permission.Split('|');
            var hasPermission = context.User.Claims
                .Any(c => c.Type == "permission" && anyOf.Contains(c.Value));

            if (hasPermission)
                context.Succeed(requirement);

            return Task.CompletedTask;
        }
    }
}