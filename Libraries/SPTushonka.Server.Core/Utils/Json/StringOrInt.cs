namespace SPTarkov.Server.Core.Utils.Json;

public union StringOrInt(string, int)
{
    public string? String
    {
        get { return Value as string; }
    }

    public int? Int
    {
        get { return Value is int number ? number : null; }
    }

    public bool IsString
    {
        get { return Value is string; }
    }

    public bool IsInt
    {
        get { return Value is int; }
    }

    public static bool operator ==(StringOrInt left, StringOrInt right)
    {
        return Equals(left.Value, right.Value);
    }

    public static bool operator !=(StringOrInt left, StringOrInt right)
    {
        return !Equals(left.Value, right.Value);
    }

    public override bool Equals(object? obj)
    {
        return obj is StringOrInt other && Equals(Value, other.Value);
    }

    public override int GetHashCode()
    {
        return Value?.GetHashCode() ?? 0;
    }

    public override string? ToString()
    {
        return Value?.ToString();
    }
}
