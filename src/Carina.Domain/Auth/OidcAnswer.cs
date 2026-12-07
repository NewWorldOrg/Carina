namespace Carina.Domain.Auth;

public sealed record OidcFault(string Said, Exception? Thrown = null);

public sealed record OidcAnswer<T>(T? Value, OidcFault? Fault)
    where T : class
{
    public static OidcAnswer<T> Of(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return new OidcAnswer<T>(value, null);
    }

    public static OidcAnswer<T> Failed(string said, Exception? thrown = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);

        return new OidcAnswer<T>(null, new OidcFault(said, thrown));
    }

    public static OidcAnswer<T> Failed(OidcFault fault)
    {
        ArgumentNullException.ThrowIfNull(fault);

        return new OidcAnswer<T>(null, fault);
    }
}
