using Npgsql;

namespace SmartDesk.Infrastructure.Persistence;

// The database's address as Npgsql takes it (ADR-0068): keywords, "Host=...;Database=...", as
// it stands - or a URL, the way hosted databases hand theirs out
// ("postgresql://user:password@host/db?sslmode=require&channel_binding=require"), which Npgsql
// doesn't read itself, turned into keywords. Of the URL's query, the TLS and channel binding
// settings are kept; anything else is a driver's own and left out.
public static class PostgresConnectionString
{
    public const int DefaultPort = 5432;

    public static string? Normalize(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || (uri.Scheme != "postgres" && uri.Scheme != "postgresql"))
        {
            return value;
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : DefaultPort,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            // A hosted database speaks TLS, not Kerberos: without this, every connection looks
            // for the GSSAPI library first, which the app's image doesn't have.
            GssEncryptionMode = GssEncryptionMode.Disable,
        };

        var credentials = uri.UserInfo.Split(':', 2);
        if (credentials[0].Length > 0)
        {
            builder.Username = Uri.UnescapeDataString(credentials[0]);
        }

        if (credentials.Length > 1)
        {
            builder.Password = Uri.UnescapeDataString(credentials[1]);
        }

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]).ToLowerInvariant();
            var setting = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]).Replace("-", "") : string.Empty;
            switch (key)
            {
                case "sslmode" when Enum.TryParse<SslMode>(setting, ignoreCase: true, out var sslMode):
                    builder.SslMode = sslMode;
                    break;
                case "channel_binding" when Enum.TryParse<ChannelBinding>(setting, ignoreCase: true, out var binding):
                    builder.ChannelBinding = binding;
                    break;
            }
        }

        return builder.ConnectionString;
    }
}
