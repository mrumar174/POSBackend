using Microsoft.AspNetCore.Authorization;

namespace POS.Web.Authorization
{
    public class RequirePermissionAttribute : AuthorizeAttribute
    {
        /// <summary>The caller needs at least ONE of the listed permissions.</summary>
        public RequirePermissionAttribute(params string[] anyOf) : base()
        {
            AnyOf = anyOf;
            Policy = $"Permission:{string.Join('|', anyOf)}";
        }

        public string[] AnyOf { get; }
    }
}