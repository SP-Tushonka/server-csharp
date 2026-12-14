using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Auth;
using SPTarkov.Server.Web.Utils;

namespace SPTarkov.Server.Web.Services;

[Injectable(InjectionType.Singleton)]
public class AuthService(
    ISptLogger<AuthService> logger,
    HttpConfig httpConfig,
    JsonUtil jsonUtil,
    IPasswordHasher passwordHasher,
    SignInThrottle signInThrottle
) : IOnLoad
{
    internal const string AuthenticationScheme = "SptWebCookie";
    internal const string AdministratorPolicy = "Administrator";
    internal const string LoginPagePath = "/login";
    internal const string LoginPath = "/spt-web-auth/login";
    internal const string LogoutPath = "/spt-web-auth/logout";
    internal const string IsAdministratorClaimType = "isAdministrator";
    internal const string IsAdministratorClaimValue = "true";

    internal const string ChangePasswordPagePath = "/change-password";
    internal const string ChangePasswordPath = "/spt-web-auth/change-password";

    private const string MustChangePasswordClaimType = "mustChangePassword";
    private const string AutomaticClaimType = "automaticSignIn";
    private const string PasswordStampClaimType = "passwordStamp";
    private const string TrueClaimValue = "true";

    internal IReadOnlyList<AuthUserCredential> Credentials
    {
        get { return _credentials.AsReadOnly(); }
    }

    private const string UserCredentialsPath = "./user/credentials";
    private const string UserCredentialsFileName = "credentials.json";

    // Every request reads this list, so adding or removing a user replaces it instead of changing it
    private List<AuthUserCredential> _credentials = null!;
    private readonly SemaphoreSlim _saveLock = new(1);

    // Each check uses 64 MB, so many sign-ins at once could run the server out of memory
    private readonly SemaphoreSlim _passwordChecks = new(2);

    public async Task OnLoadAsync(CancellationToken stoppingToken)
    {
        await CreateOrLoadUserCredentials();

        var authenticationConfig = httpConfig.WebAuthenticationConfig;
        if (!authenticationConfig.Enabled || !authenticationConfig.EnableDefaultUser)
        {
            return;
        }

        logger.Info("Web authentication is enabled.");

        var reachableFromOutside = !IPAddress.TryParse(httpConfig.Ip, out var address) || !IPAddress.IsLoopback(address);
        if (reachableFromOutside && authenticationConfig.AllowDefaultUserFromAnyIp && DefaultUserRequiresPasswordChange())
        {
            logger.Warning(
                $"The SIC user '{authenticationConfig.DefaultUser.Username}' still has its starting password and other machines can reach this server. Sign in to the SIC and change it."
            );
        }
    }

    internal bool ShouldBypassCredentials(HttpContext httpContext)
    {
        var authenticationConfig = httpConfig.WebAuthenticationConfig;

        return !authenticationConfig.Enabled || (!authenticationConfig.RequireCredentialsOnLocalhost && LocalVisitor.IsLocal(httpContext));
    }

    /// <summary>
    ///     Create the user for visitors who are let in without a password
    /// </summary>
    /// <returns>The default user, marked as signed in automatically</returns>
    public ClaimsPrincipal CreateAutomaticPrincipal()
    {
        var defaultUser = httpConfig.WebAuthenticationConfig.DefaultUser;
        if (TryGetCredentials(defaultUser.Username, out var credential) && credential is not null)
        {
            defaultUser = credential;
        }

        return CreatePrincipal(defaultUser.Username, defaultUser.IsAdministrator, [new Claim(AutomaticClaimType, TrueClaimValue)]);
    }

    /// <summary>
    ///     Check whether a visitor was let in without a password
    /// </summary>
    /// <param name="user">User of the request</param>
    /// <returns>True when no password was asked</returns>
    public static bool IsAutomatic(ClaimsPrincipal user)
    {
        return user.HasClaim(AutomaticClaimType, TrueClaimValue);
    }

    /// <summary>
    ///     Check whether a user signed in with a starting password
    /// </summary>
    /// <param name="user">User of the request</param>
    /// <returns>True until the password is changed</returns>
    public static bool MustChangePassword(ClaimsPrincipal user)
    {
        return user.HasClaim(MustChangePasswordClaimType, TrueClaimValue);
    }

    /// <summary>
    ///     Rebuild a signed in user from the stored credentials
    /// </summary>
    /// <param name="user">User from the sign-in cookie</param>
    /// <returns>User with its current rights, null when the user was deleted, disabled or got a new password since signing in</returns>
    public ClaimsPrincipal? RefreshPrincipal(ClaimsPrincipal user)
    {
        if (!TryGetCredentials(user.Identity?.Name ?? string.Empty, out var credential) || credential is null)
        {
            return null;
        }

        var authenticationConfig = httpConfig.WebAuthenticationConfig;
        if (credential.Username == authenticationConfig.DefaultUser.Username && !authenticationConfig.EnableDefaultUser)
        {
            return null;
        }

        return user.HasClaim(PasswordStampClaimType, GetPasswordStamp(credential)) ? CreateSignedInPrincipal(credential) : null;
    }

    /// <summary>
    ///     Check whether the user of an open tab still matches the stored credentials
    /// </summary>
    /// <param name="user">User the tab was opened with</param>
    /// <returns>False when the tab has to reload</returns>
    public bool IsSessionCurrent(ClaimsPrincipal user)
    {
        if (IsAutomatic(user))
        {
            return true;
        }

        var refreshed = RefreshPrincipal(user);

        return refreshed is not null
            && MustChangePassword(refreshed) == MustChangePassword(user)
            && refreshed.HasClaim(IsAdministratorClaimType, IsAdministratorClaimValue)
                == user.HasClaim(IsAdministratorClaimType, IsAdministratorClaimValue);
    }

    internal bool TryGetCredentials(string username, out AuthUserCredential? credential)
    {
        credential = _credentials.FirstOrDefault(c => c.Username == username);
        return credential != null;
    }

    public async Task<bool> TryCreateUser(string username, string password, bool isAdministrator)
    {
        if (TryGetCredentials(username, out _))
        {
            return false;
        }

        _credentials =
        [
            .. _credentials,
            new AuthUserCredential
            {
                Username = username,
                Password = passwordHasher.Hash(password),
                IsAdministrator = isAdministrator,
                MustChangePassword = IsStartingPassword(username, password),
            },
        ];
        await SaveCredentials();

        return true;
    }

    /// <summary>
    ///     Check whether a password is the one in http.json that the default user starts with
    /// </summary>
    /// <param name="username">User the password is for</param>
    /// <param name="password">Password in plain text</param>
    /// <returns>True for the default user's starting password</returns>
    public bool IsStartingPassword(string username, string password)
    {
        var defaultUser = httpConfig.WebAuthenticationConfig.DefaultUser;

        return username == defaultUser.Username && password == defaultUser.Password;
    }

    /// <summary>
    ///     Check whether a user has to give their current password to change it
    /// </summary>
    /// <param name="user">User of the request</param>
    /// <returns>False for visitors let in without a password and for those still on a starting password</returns>
    public static bool NeedsCurrentPassword(ClaimsPrincipal user)
    {
        return !IsAutomatic(user) && !MustChangePassword(user);
    }

    /// <summary>
    ///     Change the password of the signed in user
    /// </summary>
    /// <param name="user">User of the request</param>
    /// <param name="currentPassword">Current password, ignored when <see cref="NeedsCurrentPassword"/> is false</param>
    /// <param name="newPassword">Password to set</param>
    /// <param name="address">Address the request came from</param>
    /// <returns>Whether the password was changed, or why not</returns>
    public async Task<PasswordChangeResult> ChangePasswordAsync(
        ClaimsPrincipal user,
        string currentPassword,
        string newPassword,
        string address
    )
    {
        if (
            string.IsNullOrWhiteSpace(newPassword)
            || !TryGetCredentials(user.Identity?.Name ?? string.Empty, out var credential)
            || credential is null
        )
        {
            return PasswordChangeResult.Failed;
        }

        if (NeedsCurrentPassword(user))
        {
            if (signInThrottle.Begin(address) > TimeSpan.Zero)
            {
                return PasswordChangeResult.TooManyTries;
            }

            if (!await IsPasswordAsync(currentPassword, credential.Password))
            {
                return PasswordChangeResult.WrongPassword;
            }

            signInThrottle.Clear(address);
        }

        if (IsStartingPassword(credential.Username, newPassword) || await IsPasswordAsync(newPassword, credential.Password))
        {
            return PasswordChangeResult.SamePassword;
        }

        var hadStartingPassword = credential.MustChangePassword == true;
        await SetPasswordAsync(credential, newPassword);

        if (hadStartingPassword)
        {
            logger.Warning($"The starting password of SIC user '{credential.Username}' was changed from {address}.");
        }

        return PasswordChangeResult.Changed;
    }

    /// <summary>
    ///     Set the password of any user without asking for the current one
    /// </summary>
    /// <param name="username">User to change</param>
    /// <param name="password">Password to set</param>
    /// <returns>False when the user does not exist or the password is the starting one</returns>
    public async Task<bool> TryUpdateUserPassword(string username, string password)
    {
        if (!TryGetCredentials(username, out var credential) || credential is null || IsStartingPassword(username, password))
        {
            return false;
        }

        await SetPasswordAsync(credential, password);

        return true;
    }

    private async Task SetPasswordAsync(AuthUserCredential credential, string password)
    {
        credential.Password = passwordHasher.Hash(password);
        credential.MustChangePassword = false;

        await SaveCredentials();
    }

    private async Task<bool> IsPasswordAsync(string password, string encodedHash)
    {
        await _passwordChecks.WaitAsync();
        try
        {
            return passwordHasher.Verify(password, encodedHash, out _);
        }
        finally
        {
            _passwordChecks.Release();
        }
    }

    public async Task<bool> TryDeleteUser(string username)
    {
        if (!TryGetCredentials(username, out var credential) || credential is null)
        {
            return false;
        }

        List<AuthUserCredential> remaining = [.. _credentials];
        remaining.Remove(credential);
        _credentials = remaining;

        await SaveCredentials();
        return true;
    }

    public async Task<bool> TryUpdateUserAdministrator(string username, bool isAdministrator)
    {
        if (!TryGetCredentials(username, out var credential) || credential is null)
        {
            return false;
        }

        credential.IsAdministrator = isAdministrator;
        await SaveCredentials();

        return true;
    }

    /// <summary>
    ///     Check a sign-in. Addresses with too many wrong passwords are refused before the password is looked at
    /// </summary>
    /// <param name="username">Name of the user</param>
    /// <param name="password">Password in plain text</param>
    /// <param name="httpContext">Request the sign-in came with</param>
    /// <returns>The signed in user, or how long to wait</returns>
    public async Task<SignInAttempt> SignInAsync(string username, string password, HttpContext httpContext)
    {
        var address = GetAddress(httpContext);
        var wait = signInThrottle.Begin(address);
        if (wait > TimeSpan.Zero)
        {
            return new SignInAttempt(null, wait);
        }

        await _passwordChecks.WaitAsync(httpContext.RequestAborted);
        try
        {
            var user = await ValidateCredentialsAsync(username, password, httpContext);
            if (user is not null)
            {
                signInThrottle.Clear(address);
            }

            return new SignInAttempt(user, TimeSpan.Zero);
        }
        finally
        {
            _passwordChecks.Release();
        }
    }

    internal static string GetAddress(HttpContext httpContext)
    {
        return httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private async Task<ClaimsPrincipal?> ValidateCredentialsAsync(string username, string password, HttpContext httpContext)
    {
        var authenticationConfig = httpConfig.WebAuthenticationConfig;
        var defaultUser = authenticationConfig.DefaultUser;
        if (username == defaultUser.Username)
        {
            if (!authenticationConfig.EnableDefaultUser)
            {
                return null;
            }

            if (!authenticationConfig.AllowDefaultUserFromAnyIp && !LocalVisitor.IsLocal(httpContext))
            {
                return null;
            }
        }

        if (!TryGetCredentials(username, out var credentials) || credentials is null)
        {
            // Spend the same work on a missing user as a real verification.
            _ = passwordHasher.Verify(password, passwordHasher.DummyHash, out _);

            return null;
        }

        if (!passwordHasher.Verify(password, credentials.Password, out var needsRehash))
        {
            return null;
        }

        // Upgrade hashes created with out-of-date parameters on the next successful login.
        // ReSharper disable once InvertIf
        if (needsRehash)
        {
            credentials.Password = passwordHasher.Hash(password);

            try
            {
                await SaveCredentials();
            }
            catch (Exception exception)
            {
                logger.Warning($"Failed to persist rehashed web credential for '{credentials.Username}': {exception.Message}");
            }
        }

        return CreateSignedInPrincipal(credentials);
    }

    /// <summary>
    ///     Keep addresses on this server and replace everything else with the home page
    /// </summary>
    /// <param name="returnUrl">Address from the request</param>
    /// <returns>Address that is safe to redirect to</returns>
    public static string GetSafeReturnUrl(string? returnUrl)
    {
        return returnUrl is not null && returnUrl.StartsWith('/') && RedirectHttpResult.IsLocalUrl(returnUrl) ? returnUrl : "/";
    }

    internal static string AddLoginError(string failureUrl, TimeSpan wait)
    {
        var separator = failureUrl.Contains('?') ? '&' : '?';
        var error = wait > TimeSpan.Zero ? $"authWait={(int)Math.Ceiling(wait.TotalSeconds)}" : "authError=1";

        return $"{failureUrl}{separator}{error}";
    }

    internal static string GetChangePasswordPageUrl(string returnUrl, PasswordChangeResult? result = null)
    {
        var url = $"{ChangePasswordPagePath}?returnUrl={Uri.EscapeDataString(GetSafeReturnUrl(returnUrl))}";

        return result is null ? url : $"{url}&result={result}";
    }

    internal static string GetLoginPageUrl(string returnUrl)
    {
        return $"{LoginPagePath}?returnUrl={Uri.EscapeDataString(GetSafeReturnUrl(returnUrl))}";
    }

    internal static string GetNoPermissionsUrl(string returnUrl)
    {
        return $"{GetLoginPageUrl(returnUrl)}&noPermissions=1";
    }

    internal ClaimsPrincipal? CreateSignedInPrincipal(string username)
    {
        return TryGetCredentials(username, out var credential) && credential is not null ? CreateSignedInPrincipal(credential) : null;
    }

    private static ClaimsPrincipal CreateSignedInPrincipal(AuthUserCredential credential)
    {
        List<Claim> claims = [new(PasswordStampClaimType, GetPasswordStamp(credential))];
        if (credential.MustChangePassword == true)
        {
            claims.Add(new Claim(MustChangePasswordClaimType, TrueClaimValue));
        }

        return CreatePrincipal(credential.Username, credential.IsAdministrator, claims);
    }

    private static ClaimsPrincipal CreatePrincipal(string username, bool isAdministrator, List<Claim> extraClaims)
    {
        List<Claim> claims = [new(ClaimTypes.Name, username), new(ClaimTypes.NameIdentifier, username), .. extraClaims];
        if (isAdministrator)
        {
            claims.Add(new Claim(IsAdministratorClaimType, IsAdministratorClaimValue));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationScheme));
    }

    private static string GetPasswordStamp(AuthUserCredential credential)
    {
        // Every stored hash has its own random salt, so this changes with each new password
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credential.Password)));
    }

    private async Task CreateOrLoadUserCredentials()
    {
        var fullPath = Path.GetFullPath(UserCredentialsPath);
        var credentialsPath = Path.Combine(fullPath, UserCredentialsFileName);

        if (!Directory.Exists(fullPath))
        {
            Directory.CreateDirectory(fullPath);
        }

        if (File.Exists(credentialsPath))
        {
            _credentials =
                await jsonUtil.DeserializeFromFileAsync<List<AuthUserCredential>>(credentialsPath)
                ?? throw new NullReferenceException("Could not deserialize credentials.json");

            await MigratePlaintextCredentials();
            await MigrateDefaultPasswordRequirement();

            return;
        }

        var defaultUser = httpConfig.WebAuthenticationConfig.DefaultUser;

        _credentials =
        [
            new AuthUserCredential
            {
                Username = defaultUser.Username,
                Password = passwordHasher.Hash(defaultUser.Password),
                IsAdministrator = defaultUser.IsAdministrator,
                MustChangePassword = true,
            },
        ];

        await SaveCredentials();
    }

    private async Task MigrateDefaultPasswordRequirement()
    {
        var defaultUser = httpConfig.WebAuthenticationConfig.DefaultUser;

        var credential = _credentials.FirstOrDefault(x => string.Equals(x.Username, defaultUser.Username, StringComparison.Ordinal));

        if (credential is null || credential.MustChangePassword is not null)
        {
            return;
        }

        credential.MustChangePassword = DefaultUserRequiresPasswordChange();

        await SaveCredentials();
    }

    private async Task MigratePlaintextCredentials()
    {
        // Unhashed, plaintext passwords are hashed in place. This allows server administrators to manually set account passwords and have
        // them hashed on next server reload. Empty entries are left alone as they cannot be meaningfully hashed.
        var migratedCount = 0;
        foreach (var credential in _credentials)
        {
            if (string.IsNullOrEmpty(credential.Password) || passwordHasher.IsEncodedHash(credential.Password))
            {
                continue;
            }

            credential.Password = passwordHasher.Hash(credential.Password);
            migratedCount++;
        }

        if (migratedCount > 0)
        {
            await SaveCredentials();
            logger.Warning($"Migrated {migratedCount} plaintext web credentials to hashes.");
        }
    }

    /// <summary>
    ///     Check whether the default user still has the password from http.json
    /// </summary>
    /// <returns>True until that password is changed</returns>
    public bool DefaultUserRequiresPasswordChange()
    {
        var defaultUser = httpConfig.WebAuthenticationConfig.DefaultUser;

        if (!httpConfig.WebAuthenticationConfig.EnableDefaultUser)
        {
            return false;
        }

        if (!TryGetCredentials(defaultUser.Username, out var credential) || credential is null)
        {
            return false;
        }

        if (credential.MustChangePassword is not null)
        {
            return credential.MustChangePassword.Value;
        }

        return passwordHasher.Verify(defaultUser.Password, credential.Password, out _);
    }

    private async Task SaveCredentials()
    {
        await _saveLock.WaitAsync();
        try
        {
            var text = jsonUtil.Serialize(_credentials);
            await File.WriteAllTextAsync(Path.Combine(Path.GetFullPath(UserCredentialsPath), UserCredentialsFileName), text);
        }
        finally
        {
            _saveLock.Release();
        }
    }
}
