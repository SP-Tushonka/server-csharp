using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Endpoints;
using SPTarkov.Server.Web.Services;

namespace SPTarkov.Server.Web;

/// <summary>
///     Sign-in rules of SIC and mod pages. A page without a rule needs a signed in user, and
///     <see cref="AllowAnonymousAttribute"/> keeps it public.
/// </summary>
public static class PageAccess
{
    /// <summary>
    ///     Get the sign-in rules of a page
    /// </summary>
    /// <param name="pageType">Page component</param>
    /// <returns>Rules to check, null when anyone may open the page</returns>
    public static IAuthorizeData[]? GetRules(Type pageType)
    {
        List<IAuthorizeData> rules = [];
        foreach (var attribute in pageType.GetCustomAttributes(true))
        {
            if (attribute is IAllowAnonymous)
            {
                return null;
            }

            if (attribute is IAuthorizeData rule)
            {
                rules.Add(rule);
            }
        }

        return rules.Count > 0 ? [.. rules] : [new AuthorizeAttribute()];
    }

    /// <summary>
    ///     Give a page endpoint the sign-in rule when it has none
    /// </summary>
    /// <param name="endpoint">Endpoint to change</param>
    public static void RequireSignIn(EndpointBuilder endpoint)
    {
        // Endpoints that are not pages are left alone, since mods add some for the game, which never signs in
        var isPage = false;
        foreach (var metadata in endpoint.Metadata)
        {
            if (metadata is IAllowAnonymous or IAuthorizeData)
            {
                return;
            }

            isPage |= metadata is ComponentTypeMetadata;
        }

        if (isPage)
        {
            endpoint.Metadata.Add(new AuthorizeAttribute());
        }
    }

    /// <summary>
    ///     Check whether a starting password keeps the user out of a page
    /// </summary>
    /// <param name="user">User opening the page</param>
    /// <param name="pageType">Page component</param>
    /// <returns>False while the user has to change their password first</returns>
    public static bool IsOpenTo(ClaimsPrincipal user, Type pageType)
    {
        return !AuthService.MustChangePassword(user) || Attribute.IsDefined(pageType, typeof(AllowStartingPasswordAttribute));
    }

    /// <summary>
    ///     Check whether an endpoint stays closed until the starting password is changed
    /// </summary>
    /// <param name="endpoint">Endpoint of the request</param>
    /// <returns>True for pages and protected endpoints</returns>
    public static bool NeedsChangedPassword(Endpoint? endpoint)
    {
        if (endpoint is null || endpoint.Metadata.GetMetadata<AllowStartingPasswordAttribute>() is not null)
        {
            return false;
        }

        return endpoint.Metadata.GetMetadata<ComponentTypeMetadata>() is not null
            || endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null;
    }
}
