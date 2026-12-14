namespace SPTarkov.Server.Web.Models.Auth;

public enum PasswordChangeResult
{
    Changed,
    Failed,
    Mismatch,
    SamePassword,
    WrongPassword,
    TooManyTries,
    FormExpired,
}
