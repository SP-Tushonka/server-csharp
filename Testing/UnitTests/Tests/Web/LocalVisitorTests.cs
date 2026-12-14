using System.Net;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;
using SPTarkov.Server.Web.Utils;

namespace UnitTests.Tests.Web;

[TestFixture]
public class LocalVisitorTests
{
    private const string Lan = "192.168.1.20";

    [TestCase("127.0.0.1", "127.0.0.1")]
    [TestCase("::1", "localhost")]
    [TestCase("::1", "[::1]")]
    [TestCase(Lan, Lan)]
    public void ConnectionsFromThisPcAreLocal(string remote, string host)
    {
        Assert.That(LocalVisitor.IsDirectLocalRequest(CreateContext(remote, host)), Is.True);
    }

    [TestCase("203.0.113.5", Lan)]
    [TestCase("192.168.1.21", Lan)]
    public void OtherMachinesAreNotLocal(string remote, string host)
    {
        Assert.That(LocalVisitor.IsDirectLocalRequest(CreateContext(remote, host)), Is.False);
    }

    [TestCase("X-Forwarded-For")]
    [TestCase("X-Real-IP")]
    [TestCase("Forwarded")]
    public void ProxiedRequestsAreNotLocal(string header)
    {
        var context = CreateContext("127.0.0.1", "127.0.0.1");
        context.Request.Headers[header] = "127.0.0.1";

        Assert.That(LocalVisitor.IsDirectLocalRequest(context), Is.False);
    }

    [Test]
    public void DomainNamesAreNotLocal()
    {
        Assert.That(LocalVisitor.IsDirectLocalRequest(CreateContext("127.0.0.1", "evil.example")), Is.False);
    }

    [Test]
    public void RequestsThatWereNeverCheckedAreNotLocal()
    {
        Assert.That(LocalVisitor.IsLocal(CreateContext("127.0.0.1", "127.0.0.1")), Is.False);
    }

    private static DefaultHttpContext CreateContext(string remote, string host)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Connection.LocalIpAddress = IPAddress.Parse(Lan);
        context.Request.Host = new HostString(host, 6969);
        return context;
    }
}
