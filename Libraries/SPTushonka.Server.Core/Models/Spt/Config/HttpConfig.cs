using System.Text.Json.Serialization;

namespace SPTarkov.Server.Core.Models.Spt.Config;

public record HttpConfig : BaseConfig
{
    [JsonPropertyName("kind")]
    public override string Kind { get; set; } = "spt-http";

    /// <summary>
    ///     Address used by webserver
    /// </summary>
    [JsonPropertyName("ip")]
    public required string Ip { get; set; }

    [JsonPropertyName("port")]
    public required int Port { get; set; }

    /// <summary>
    ///     Address used by game client to connect to
    /// </summary>
    [JsonPropertyName("backendIp")]
    public required string BackendIp { get; set; }

    [JsonPropertyName("backendPort")]
    public required int BackendPort { get; set; }

    [JsonPropertyName("logRequests")]
    public required bool LogRequests { get; set; }

    /// <summary>
    ///     Write full response bodies to the request log, debugging only. Responses reach tens of megabytes
    /// </summary>
    [JsonPropertyName("logResponseBodies")]
    public bool LogResponseBodies { get; set; }

    /// <summary>
    ///     e.g. "SPT_Data/Server/images/traders/579dc571d53a0658a154fbec.png": "SPT_Data/Server/images/traders/NewTraderImage.png"
    /// </summary>
    [JsonPropertyName("serverImagePathOverride")]
    public required Dictionary<string, string> ServerImagePathOverride { get; set; }

    /// <summary>
    ///     IP addresses or ranges of reverse proxies on other machines, e.g. "172.18.0.0/16".
    ///     The X-Forwarded-For header is only read from these and from proxies on this PC.
    /// </summary>
    [JsonPropertyName("trustedProxies")]
    public List<string> TrustedProxies { get; set; } = [];

    [JsonPropertyName("webAuthenticationConfig")]
    public required WebAuthenticationConfig WebAuthenticationConfig { get; set; }
}

public record WebAuthenticationConfig
{
    [JsonPropertyName("enabled")]
    public required bool Enabled { get; set; }

    [JsonPropertyName("enableDefaultUser")]
    public required bool EnableDefaultUser { get; set; }

    [JsonPropertyName("allowDefaultUserFromAnyIp")]
    public required bool AllowDefaultUserFromAnyIp { get; set; }

    [JsonPropertyName("requireCredentialsOnLocalhost")]
    public required bool RequireCredentialsOnLocalhost { get; set; }

    [JsonPropertyName("defaultUser")]
    public required AuthUserCredential DefaultUser { get; set; }
}

public record AuthUserCredential
{
    [JsonPropertyName("username")]
    public required string Username { get; set; }

    [JsonPropertyName("password")]
    public required string Password { get; set; }

    /// <summary>
    ///     Gets or sets whether this user can access administrator-only web pages
    /// </summary>
    [JsonPropertyName("isAdministrator")]
    public required bool IsAdministrator { get; set; }

    [JsonPropertyName("mustChangePassword")]
    public bool? MustChangePassword { get; set; }
}
