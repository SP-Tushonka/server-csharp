namespace SPTarkov.Server.Web;

/// <summary>
///     Keeps a page open to users who still have to change their starting password
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AllowStartingPasswordAttribute : Attribute;
