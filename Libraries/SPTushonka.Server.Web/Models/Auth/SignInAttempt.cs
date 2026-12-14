using System.Security.Claims;

namespace SPTarkov.Server.Web.Models.Auth;

/// <param name="User">The signed in user, null when the sign-in was refused</param>
/// <param name="Wait">How long to wait before the next try, zero when the password was checked</param>
public record SignInAttempt(ClaimsPrincipal? User, TimeSpan Wait);
