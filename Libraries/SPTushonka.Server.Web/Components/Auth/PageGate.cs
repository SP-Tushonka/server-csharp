using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace SPTarkov.Server.Web.Components.Auth;

/// <summary>
///     Applies <see cref="PageAccess"/> when Blazor moves between pages without a new request
/// </summary>
public class PageGate : AuthorizeViewCore
{
    [Parameter]
    [EditorRequired]
    public required Type PageType { get; set; }

    protected override IAuthorizeData[]? GetAuthorizeData()
    {
        return PageAccess.GetRules(PageType);
    }
}
