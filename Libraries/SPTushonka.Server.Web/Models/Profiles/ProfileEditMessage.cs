namespace SPTarkov.Server.Web.Models.Profiles;

/// <summary>
///     Validation error or note from a profile edit
/// </summary>
/// <param name="Key">Web locale key of the text</param>
/// <param name="Args">Values to format into the text</param>
public sealed record ProfileEditMessage(string Key, params object[] Args);
