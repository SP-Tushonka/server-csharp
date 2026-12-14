using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using NUnit.Framework;
using SPTarkov.Server.Web;

namespace UnitTests.Tests.Web;

[TestFixture]
public class PageAccessTests
{
    [Test]
    public void OnlyTheSignInAndShopPagesArePublic()
    {
        List<string> publicPages = [];
        foreach (var type in typeof(SPTWeb).Assembly.GetTypes())
        {
            if (type.IsDefined(typeof(RouteAttribute)) && PageAccess.GetRules(type) is null)
            {
                publicPages.Add(type.Name);
            }
        }

        Assert.That(publicPages, Is.EquivalentTo(new[] { "LoginPage", "ExpansionsPage" }));
    }

    [Test]
    public void PagesWithoutARuleNeedASignedInUser()
    {
        var rules = PageAccess.GetRules(typeof(PlainPage));

        Assert.That(rules, Has.Length.EqualTo(1));
        Assert.That(rules![0].Policy, Is.Null);
    }

    [Test]
    public void PagesKeepTheirOwnRule()
    {
        var rules = PageAccess.GetRules(typeof(AdministratorPage));

        Assert.That(rules, Has.Length.EqualTo(1));
        Assert.That(rules![0].Policy, Is.EqualTo("Administrator"));
        Assert.That(PageAccess.GetRules(typeof(PublicPage)), Is.Null);
    }

    [Test]
    public void PageEndpointsGetTheSignInRule()
    {
        var endpoint = CreateEndpoint(new ComponentTypeMetadata(typeof(PlainPage)));

        PageAccess.RequireSignIn(endpoint);

        Assert.That(endpoint.Metadata.OfType<IAuthorizeData>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void PublicPagesAndGameEndpointsAreLeftAlone()
    {
        var publicPage = CreateEndpoint(new ComponentTypeMetadata(typeof(PublicPage)), new AllowAnonymousAttribute());
        var gameRoute = CreateEndpoint();

        PageAccess.RequireSignIn(publicPage);
        PageAccess.RequireSignIn(gameRoute);

        Assert.That(publicPage.Metadata.OfType<IAuthorizeData>(), Is.Empty);
        Assert.That(gameRoute.Metadata, Is.Empty);
    }

    [Test]
    public void StartingPasswordOnlyOpensPagesThatAllowIt()
    {
        var page = CreateEndpoint(new ComponentTypeMetadata(typeof(PlainPage))).Build();
        var download = CreateEndpoint(new AuthorizeAttribute("Administrator")).Build();
        var changePassword = CreateEndpoint(new AuthorizeAttribute(), new AllowStartingPasswordAttribute()).Build();
        var gameRoute = CreateEndpoint().Build();

        Assert.That(PageAccess.NeedsChangedPassword(page), Is.True);
        Assert.That(PageAccess.NeedsChangedPassword(download), Is.True);
        Assert.That(PageAccess.NeedsChangedPassword(changePassword), Is.False);
        Assert.That(PageAccess.NeedsChangedPassword(gameRoute), Is.False);
        Assert.That(PageAccess.NeedsChangedPassword(null), Is.False);
    }

    private static RouteEndpointBuilder CreateEndpoint(params object[] metadata)
    {
        var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("/test"), 0);
        foreach (var item in metadata)
        {
            endpoint.Metadata.Add(item);
        }

        return endpoint;
    }

    private sealed class PlainPage : ComponentBase;

    [Authorize(Policy = "Administrator")]
    private sealed class AdministratorPage : ComponentBase;

    [AllowAnonymous]
    private sealed class PublicPage : ComponentBase;
}
