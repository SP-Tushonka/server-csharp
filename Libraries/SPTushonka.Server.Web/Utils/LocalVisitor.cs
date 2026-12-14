using System.Net;

namespace SPTarkov.Server.Web.Utils;

/// <summary>
///     Tells visitors on the server PC apart from everyone else
/// </summary>
public static class LocalVisitor
{
    private static readonly object _itemKey = new();
    private static readonly string[] _proxyHeaders = ["X-Forwarded-For", "X-Forwarded-Host", "X-Real-IP", "Forwarded", "Via"];

    /// <summary>
    ///     Remember for each request whether it came from this PC. Must be added before the forwarded headers middleware,
    ///     which replaces the connection address with one the visitor can make up
    /// </summary>
    /// <param name="app">App to add it to</param>
    public static void UseLocalVisitorDetection(this IApplicationBuilder app)
    {
        app.Use(
            (context, next) =>
            {
                context.Items[_itemKey] = IsDirectLocalRequest(context);
                return next(context);
            }
        );
    }

    /// <summary>
    ///     Check whether a request was remembered as coming from this PC
    /// </summary>
    /// <param name="context">Request to check</param>
    /// <returns>False for every request when the detection was not added</returns>
    public static bool IsLocal(HttpContext context)
    {
        return context.Items.TryGetValue(_itemKey, out var isLocal) && isLocal is true;
    }

    /// <summary>
    ///     Check whether a request came from this PC without a proxy in between
    /// </summary>
    /// <param name="context">Request with its original connection address</param>
    /// <returns>True when it used localhost or an IP address from this PC</returns>
    public static bool IsDirectLocalRequest(HttpContext context)
    {
        var remoteAddress = context.Connection.RemoteIpAddress;
        if (remoteAddress is null)
        {
            return false;
        }

        if (!IPAddress.IsLoopback(remoteAddress) && !remoteAddress.Equals(context.Connection.LocalIpAddress))
        {
            return false;
        }

        foreach (var header in _proxyHeaders)
        {
            if (context.Request.Headers.ContainsKey(header))
            {
                return false;
            }
        }

        // A website can point its own domain name at this PC and have the owner's browser send requests here
        var host = context.Request.Host.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out _);
    }
}
