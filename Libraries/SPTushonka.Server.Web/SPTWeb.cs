using System.Reflection;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.FileProviders;
using MudBlazor.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Launcher;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Web.Models.Auth;
using SPTarkov.Server.Web.Services;

namespace SPTarkov.Server.Web;

public static class SPTWeb
{
    internal static IEnumerable<SptMod> _sptWebMods = [];
    internal static List<Assembly> _sptWebModsAssemblies = [];
    internal static List<string> _wwwRootDirectories = [];

    public static void InitializeSptBlazor(this WebApplicationBuilder builder, IReadOnlyList<SptMod> sptMods)
    {
        _sptWebMods = sptMods.Where(mod => mod.ModMetadata is IModBlazorMetadata).ToList();

        // Build the mod-registered pages up once, so both the SIC landing page and the launcher mod-pages route use the same list.
        builder.Services.AddSingleton<IReadOnlyList<ModPage>>(
            _sptWebMods
                .Select(mod => (mod.ModMetadata, WebMetadata: mod.ModMetadata as IModBlazorMetadata))
                .Where(mod => !string.IsNullOrWhiteSpace(mod.WebMetadata?.HomePage))
                .OrderBy(mod => mod.ModMetadata.Name)
                .Select(mod => new ModPage
                {
                    Name = mod.ModMetadata.Name,
                    HomePage = NormalizeHomePage(mod.WebMetadata!.HomePage!),
                    Description = mod.WebMetadata.HomePageDescription,
                })
                .ToList()
        );

        builder.WebHost.UseStaticWebAssets();
        builder.Services.AddMudServices();
        builder
            .Services.AddAuthentication(AuthService.AuthenticationScheme)
            .AddCookie(
                AuthService.AuthenticationScheme,
                options =>
                {
                    options.Cookie.Name = "SPT.Server.Web.Auth";
                    options.ExpireTimeSpan = TimeSpan.FromHours(8);
                    options.SlidingExpiration = true;
                    options.LoginPath = AuthService.LoginPagePath;
                    options.AccessDeniedPath = AuthService.LoginPagePath;
                    options.Events = new CookieAuthenticationEvents
                    {
                        OnValidatePrincipal = context =>
                        {
                            var authService = context.HttpContext.RequestServices.GetRequiredService<AuthService>();
                            var user = context.Principal is null ? null : authService.RefreshPrincipal(context.Principal);

                            if (user is null)
                            {
                                context.RejectPrincipal();
                            }
                            else
                            {
                                context.ReplacePrincipal(user);
                            }

                            return Task.CompletedTask;
                        },
                        OnRedirectToLogin = context =>
                        {
                            context.Response.Redirect(AuthService.GetLoginPageUrl(GetCurrentRequestUrl(context.Request)));

                            return Task.CompletedTask;
                        },
                        OnRedirectToAccessDenied = context =>
                        {
                            context.Response.Redirect(AuthService.GetNoPermissionsUrl(GetCurrentRequestUrl(context.Request)));

                            return Task.CompletedTask;
                        },
                    };
                }
            );
        builder
            .Services.AddAuthorizationBuilder()
            .AddPolicy(
                AuthService.AdministratorPolicy,
                policy => policy.RequireClaim(AuthService.IsAdministratorClaimType, AuthService.IsAdministratorClaimValue)
            );
        builder.Services.AddCascadingAuthenticationState();

        // Prevent MVC loading app parts by name into the default context
        builder.Services.AddSingleton(new ApplicationPartManager { FeatureProviders = { new ControllerFeatureProvider() } });

        var mvcBuilder = builder.Services.AddControllers();

        foreach (var assembly in _sptWebMods.SelectMany(mod => mod.Assemblies))
        {
            mvcBuilder.AddApplicationPart(assembly);
        }

        builder
            .Services.AddRazorComponents()
            .AddInteractiveServerComponents()
            // The default of 32 KB drops the connection when a larger config is edited as raw JSON
            .AddHubOptions(options => options.MaximumReceiveMessageSize = 4 * 1024 * 1024);
        builder.Services.AddScoped<AuthenticationStateProvider, SicAuthenticationStateProvider>();
    }

    /// <summary>
    ///     Set preset values in mod configs before mods load, for mods that only read their config while loading
    /// </summary>
    /// <param name="app">App the mods are registered in</param>
    public static void ApplyConfigPresetsBeforeModsLoad(this WebApplication app)
    {
        // This is not an IOnLoad because some mods refuse to work when another startup callback runs before theirs

        // Resolving the service creates every mod's config provider, which some mods are not ready for this early
        if (!ConfigEditorService.ActivePresetsHoldModConfigs())
        {
            return;
        }

        try
        {
            app.Services.GetRequiredService<ConfigEditorService>().ApplyPresetsBeforeModsLoad();
        }
        catch (Exception exception)
        {
            // Any mod's provider can throw here, which must not stop the server
            app.Services.GetRequiredService<ILogger<App>>()
                .LogWarning(exception, "Config presets could not be applied before mods load, trying again after");
        }
    }

    public static void UseSptBlazor(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILogger<App>>();

        app.UseStaticFiles();
        app.UseAuthentication();
        app.Use(
            async (context, next) =>
            {
                var authService = context.RequestServices.GetRequiredService<AuthService>();

                var isSignedIn = context.User.Identity?.IsAuthenticated == true && !AuthService.MustChangePassword(context.User);
                if (!isSignedIn && authService.ShouldBypassCredentials(context))
                {
                    context.User = authService.CreateAutomaticPrincipal();
                }

                if (AuthService.MustChangePassword(context.User) && PageAccess.NeedsChangedPassword(context.GetEndpoint()))
                {
                    context.Response.Redirect(AuthService.GetChangePasswordPageUrl(GetCurrentRequestUrl(context.Request)));
                    return;
                }

                await next();
            }
        );
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapControllers();
        app.MapPost(AuthService.LoginPath, HandleLogin).WithMetadata(new RequireAntiforgeryTokenAttribute());
        app.MapPost(AuthService.LogoutPath, HandleLogout).WithMetadata(new RequireAntiforgeryTokenAttribute());
        app.MapPost(AuthService.ChangePasswordPath, HandleChangePassword)
            .WithMetadata(new RequireAntiforgeryTokenAttribute(), new AllowStartingPasswordAttribute())
            .RequireAuthorization();
        app.MapGet("/profiles/{profileId}/download", HandleProfileDownload).RequireAuthorization(AuthService.AdministratorPolicy);
        app.MapGet("/configs/presets/{presetId}/export", HandlePresetExport).RequireAuthorization(AuthService.AdministratorPolicy);

        var razorBuilder = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
        razorBuilder.Add(PageAccess.RequireSignIn);
        var routableComponents = ModRouteValidator.GetRoutableComponents([typeof(SPTWeb).Assembly]);

        foreach (var mod in _sptWebMods)
        {
            var routeError = FindModRouteError(mod, routableComponents, app.Services, out var modComponents);
            if (routeError is null)
            {
                routableComponents.AddRange(modComponents);
                foreach (var assembly in mod.Assemblies)
                {
                    razorBuilder.AddAdditionalAssemblies(assembly);
                    _sptWebModsAssemblies.Add(assembly);
                }
            }
            else
            {
                logger.LogError("SIC pages from mod {modName} were not loaded because of a bad page route. {routeError}", mod.ModMetadata.Name, routeError);
            }

            var webMetadata =
                mod.ModMetadata as IModBlazorMetadata
                ?? throw new InvalidOperationException("Web Metadata is null but yet it is included in _sptWebMods?");
            var modAssembly = mod.ModMetadata.GetType().Assembly;

            var location = Path.GetDirectoryName(modAssembly.Location);

            if (!string.IsNullOrEmpty(location) && Directory.Exists(Path.Combine(location, "wwwroot")))
            {
                var wwwrootDirectory = modAssembly.GetName().Name;

                if (!string.IsNullOrEmpty(webMetadata.WWWRootUrl))
                {
                    wwwrootDirectory = webMetadata.WWWRootUrl;
                }

                if (wwwrootDirectory is null)
                {
                    logger.LogWarning("Could not determine wwwroot directory for mod {modName}", mod.ModMetadata.Name);
                    continue;
                }

                if (_wwwRootDirectories.Contains(wwwrootDirectory))
                {
                    throw new InvalidOperationException($"A www root directory on url /{wwwrootDirectory}/ already exists!");
                }

                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation(
                        "Mod {modName} has a wwwroot, mapping to /{modAssemblyName}/",
                        mod.ModMetadata.Name,
                        wwwrootDirectory
                    );
                }

                app.UseStaticFiles(
                    new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(Path.Combine(location, "wwwroot")),
                        RequestPath = $"/{wwwrootDirectory}",
                    }
                );

                _wwwRootDirectories.Add(wwwrootDirectory);
            }
        }
    }

    private static string? FindModRouteError(
        SptMod mod,
        List<Type> acceptedComponents,
        IServiceProvider services,
        out List<Type> modComponents
    )
    {
        try
        {
            modComponents = ModRouteValidator.GetRoutableComponents(mod.Assemblies);

            return ModRouteValidator.FindRouteError([.. acceptedComponents, .. modComponents], services);
        }
        catch (Exception exception)
        {
            modComponents = [];

            return exception.Message;
        }
    }

    private static async Task<IResult> HandleLogin(HttpContext context, AuthService authService)
    {
        if (!HasValidFormToken(context))
        {
            return Results.Redirect($"{AuthService.LoginPagePath}?formExpired=1");
        }

        var form = await context.Request.ReadFormAsync();
        var returnUrl = AuthService.GetSafeReturnUrl(form["returnUrl"].ToString());
        var failureUrl = AuthService.GetSafeReturnUrl(form["failureUrl"].ToString());

        var attempt = await authService.SignInAsync(form["username"].ToString(), form["password"].ToString(), context);
        if (attempt.User is null)
        {
            return Results.Redirect(AuthService.AddLoginError(failureUrl, attempt.Wait));
        }

        await SignInAsync(context, attempt.User);

        return Results.Redirect(returnUrl);
    }

    private static async Task<IResult> HandleChangePassword(HttpContext context, AuthService authService)
    {
        if (!HasValidFormToken(context))
        {
            return Results.Redirect(AuthService.GetChangePasswordPageUrl("/", PasswordChangeResult.FormExpired));
        }

        var form = await context.Request.ReadFormAsync();
        var returnUrl = AuthService.GetSafeReturnUrl(form["returnUrl"].ToString());
        var newPassword = form["newPassword"].ToString();

        if (newPassword != form["confirmPassword"].ToString())
        {
            return Results.Redirect(AuthService.GetChangePasswordPageUrl(returnUrl, PasswordChangeResult.Mismatch));
        }

        var result = await authService.ChangePasswordAsync(
            context.User,
            form["currentPassword"].ToString(),
            newPassword,
            AuthService.GetAddress(context)
        );

        if (result != PasswordChangeResult.Changed)
        {
            return Results.Redirect(AuthService.GetChangePasswordPageUrl(returnUrl, result));
        }

        var user = authService.CreateSignedInPrincipal(context.User.Identity?.Name ?? string.Empty);
        if (user is not null && !AuthService.IsAutomatic(context.User))
        {
            await SignInAsync(context, user);
        }

        return Results.Redirect(returnUrl);
    }

    private static async Task HandleLogout(HttpContext context)
    {
        if (HasValidFormToken(context))
        {
            await context.SignOutAsync(AuthService.AuthenticationScheme);
        }

        context.Response.Redirect("/");
    }

    private static Task SignInAsync(HttpContext context, ClaimsPrincipal user)
    {
        return context.SignInAsync(
            AuthService.AuthenticationScheme,
            user,
            new AuthenticationProperties { IsPersistent = true, AllowRefresh = true }
        );
    }

    private static bool HasValidFormToken(HttpContext context)
    {
        return context.Features.Get<IAntiforgeryValidationFeature>()?.IsValid == true;
    }

    private static async Task<IResult> HandlePresetExport(string presetId, ConfigEditorService configEditorService)
    {
        await configEditorService.EnsurePresetsLoadedAsync();
        var preset = configEditorService.GetPreset(presetId);

        if (preset is null)
        {
            return Results.NotFound("Preset not found.");
        }

        var fileName = string.Concat(preset.Name.Split(Path.GetInvalidFileNameChars())) + ".json";

        return Results.File(
            Encoding.UTF8.GetBytes(configEditorService.ExportPreset(presetId)),
            "application/json; charset=utf-8",
            fileName
        );
    }

    private static IResult HandleProfileDownload(string profileId, SaveServer saveServer, JsonUtil jsonUtil)
    {
        if (!MongoId.IsValidMongoId(profileId))
        {
            return Results.BadRequest("Invalid profile id.");
        }

        var sessionId = new MongoId(profileId);
        if (!saveServer.ProfileExists(sessionId))
        {
            return Results.NotFound("Profile not found.");
        }

        var profile = saveServer.GetProfile(sessionId);
        var json = jsonUtil.Serialize(profile, indented: true) ?? "{}";

        return Results.File(Encoding.UTF8.GetBytes(json), "application/json; charset=utf-8", $"{profileId}.json");
    }

    private static string GetCurrentRequestUrl(HttpRequest request)
    {
        // A form address has no page to come back to
        return HttpMethods.IsGet(request.Method) ? $"{request.PathBase}{request.Path}{request.QueryString}" : "/";
    }

    private static string NormalizeHomePage(string homePage)
    {
        var trimmed = homePage.Trim();
        return trimmed.StartsWith('/') ? trimmed : $"/{trimmed}";
    }
}
