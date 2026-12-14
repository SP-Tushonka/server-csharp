using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace SPTarkov.Server.Web.Services;

/// <summary>
///     Signs open tabs out when their user was deleted, changed role or got a new password
/// </summary>
public class SicAuthenticationStateProvider(ILoggerFactory loggerFactory, AuthService authService)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval
    {
        get { return TimeSpan.FromSeconds(30); }
    }

    protected override Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken
    )
    {
        return Task.FromResult(authService.IsSessionCurrent(authenticationState.User));
    }
}
