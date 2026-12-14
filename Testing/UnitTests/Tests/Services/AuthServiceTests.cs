using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Auth;
using SPTarkov.Server.Web.Services;
using UnitTests.Mock;

namespace UnitTests.Tests.Services;

[TestFixture]
[NonParallelizable]
public class AuthServiceTests
{
    private const string CredentialsFile = "./user/credentials/credentials.json";
    private const string NewPassword = "a much better one";

    private readonly Argon2idPasswordHasher _passwordHasher = new();
    private string? _previousCredentials;
    private AuthService _authService;

    [SetUp]
    public async Task SetUp()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CredentialsFile)!);
        _previousCredentials = File.Exists(CredentialsFile) ? await File.ReadAllTextAsync(CredentialsFile) : null;
        File.Delete(CredentialsFile);
        _authService = await LoadAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        File.Delete(CredentialsFile);
        if (_previousCredentials is not null)
        {
            await File.WriteAllTextAsync(CredentialsFile, _previousCredentials);
        }
    }

    [Test]
    public async Task StartingPasswordWorksFromAnywhereButMustBeChanged()
    {
        var user = await SignInAsync("spt", "spt");

        Assert.That(user, Is.Not.Null);
        Assert.That(AuthService.MustChangePassword(user!), Is.True);
        Assert.That(AuthService.NeedsCurrentPassword(user!), Is.False);
    }

    [Test]
    public async Task AutomaticVisitorsAreNotAskedToChangeThePassword()
    {
        var user = _authService.CreateAutomaticPrincipal();

        Assert.That(AuthService.IsAutomatic(user), Is.True);
        Assert.That(AuthService.MustChangePassword(user), Is.False);
        Assert.That(_authService.IsSessionCurrent(user), Is.True);
        Assert.That(
            await _authService.ChangePasswordAsync(user, string.Empty, NewPassword, "127.0.0.1"),
            Is.EqualTo(PasswordChangeResult.Changed)
        );
    }

    [Test]
    public async Task StartingPasswordCannotBeKept()
    {
        var user = await SignInAsync("spt", "spt");

        Assert.That(await ChangeAsync(user!, string.Empty, "spt"), Is.EqualTo(PasswordChangeResult.SamePassword));
        Assert.That(await ChangeAsync(user!, string.Empty, " "), Is.EqualTo(PasswordChangeResult.Failed));
        Assert.That(await _authService.TryUpdateUserPassword("spt", "spt"), Is.False);
    }

    [Test]
    public async Task ChangingThePasswordEndsOtherSessions()
    {
        var user = await SignInAsync("spt", "spt");
        var otherSession = await SignInAsync("spt", "spt");

        Assert.That(await ChangeAsync(user!, string.Empty, NewPassword), Is.EqualTo(PasswordChangeResult.Changed));

        Assert.That(_authService.RefreshPrincipal(otherSession!), Is.Null);
        Assert.That(_authService.IsSessionCurrent(otherSession!), Is.False);
        Assert.That(await SignInAsync("spt", "spt"), Is.Null);

        var changed = await SignInAsync("spt", NewPassword);
        Assert.That(AuthService.MustChangePassword(changed!), Is.False);
    }

    [Test]
    public async Task PasswordCanBeChangedAgainWithTheCurrentOne()
    {
        await ChangeAsync((await SignInAsync("spt", "spt"))!, string.Empty, NewPassword);
        var user = await SignInAsync("spt", NewPassword);

        Assert.That(await ChangeAsync(user!, "wrong", "third"), Is.EqualTo(PasswordChangeResult.WrongPassword));
        Assert.That(await ChangeAsync(user!, NewPassword, NewPassword), Is.EqualTo(PasswordChangeResult.SamePassword));
        Assert.That(await ChangeAsync(user!, NewPassword, "third"), Is.EqualTo(PasswordChangeResult.Changed));
    }

    [Test]
    public async Task PasswordSetByAnAdministratorClearsMustChange()
    {
        Assert.That(_authService.DefaultUserRequiresPasswordChange(), Is.True);

        Assert.That(await _authService.TryUpdateUserPassword("spt", NewPassword), Is.True);

        Assert.That(_authService.DefaultUserRequiresPasswordChange(), Is.False);
    }

    [Test]
    public async Task DeletedUsersAreSignedOut()
    {
        await _authService.TryCreateUser("friend", "password", false);
        var user = await SignInAsync("friend", "password");
        Assert.That(_authService.RefreshPrincipal(user!), Is.Not.Null);

        await _authService.TryDeleteUser("friend");

        Assert.That(_authService.RefreshPrincipal(user!), Is.Null);
    }

    [Test]
    public async Task SessionsSurviveARestartButNotANewUserWithTheSameName()
    {
        await _authService.TryCreateUser("friend", "password", true);
        var user = await SignInAsync("friend", "password");

        _authService = await LoadAsync();
        Assert.That(_authService.RefreshPrincipal(user!), Is.Not.Null);

        await _authService.TryDeleteUser("friend");
        await _authService.TryCreateUser("friend", "password", true);
        Assert.That(_authService.RefreshPrincipal(user!), Is.Null);
    }

    [Test]
    public async Task RoleChangesApplyToOpenSessions()
    {
        await _authService.TryCreateUser("friend", "password", true);
        var user = await SignInAsync("friend", "password");

        await _authService.TryUpdateUserAdministrator("friend", false);

        Assert.That(_authService.IsSessionCurrent(user!), Is.False);
        Assert.That(_authService.RefreshPrincipal(user!)!.HasClaim("isAdministrator", "true"), Is.False);
    }

    [Test]
    public async Task WrongPasswordsHaveToWait()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.That((await _authService.SignInAsync("spt", "wrong", CreateRemoteContext())).Wait, Is.EqualTo(TimeSpan.Zero));
        }

        var attempt = await _authService.SignInAsync("spt", "spt", CreateRemoteContext());

        Assert.That(attempt.User, Is.Null);
        Assert.That(attempt.Wait, Is.GreaterThan(TimeSpan.Zero));
    }

    [TestCase("/status", "/status")]
    [TestCase("/configs?a=b", "/configs?a=b")]
    [TestCase("//evil.example", "/")]
    [TestCase("/\\evil.example", "/")]
    [TestCase("/\t/evil.example", "/")]
    [TestCase("https://evil.example", "/")]
    [TestCase("~/status", "/")]
    [TestCase(null, "/")]
    public void ReturnUrlsStayOnThisServer(string? returnUrl, string expected)
    {
        Assert.That(AuthService.GetSafeReturnUrl(returnUrl), Is.EqualTo(expected));
    }

    private async Task<AuthService> LoadAsync()
    {
        var httpConfig = new HttpConfig
        {
            Ip = "0.0.0.0",
            Port = 6969,
            BackendIp = "0.0.0.0",
            BackendPort = 6969,
            LogRequests = false,
            ServerImagePathOverride = [],
            WebAuthenticationConfig = new WebAuthenticationConfig
            {
                Enabled = true,
                EnableDefaultUser = true,
                AllowDefaultUserFromAnyIp = true,
                RequireCredentialsOnLocalhost = false,
                DefaultUser = new AuthUserCredential
                {
                    Username = "spt",
                    Password = "spt",
                    IsAdministrator = true,
                },
            },
        };

        var authService = new AuthService(
            new MockLogger<AuthService>(),
            httpConfig,
            DI.GetInstance().GetService<JsonUtil>(),
            _passwordHasher,
            new SignInThrottle()
        );
        await authService.OnLoadAsync(CancellationToken.None);

        return authService;
    }

    private async Task<ClaimsPrincipal?> SignInAsync(string username, string password)
    {
        return (await _authService.SignInAsync(username, password, CreateRemoteContext())).User;
    }

    private Task<PasswordChangeResult> ChangeAsync(ClaimsPrincipal user, string currentPassword, string newPassword)
    {
        return _authService.ChangePasswordAsync(user, currentPassword, newPassword, "203.0.113.5");
    }

    private static DefaultHttpContext CreateRemoteContext()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");

        return context;
    }
}
