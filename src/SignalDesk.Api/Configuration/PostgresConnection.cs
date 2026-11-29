using Npgsql;

namespace SignalDesk.Api.Configuration;

public static class PostgresConnection
{
    public static NpgsqlConnectionStringBuilder Parse(string value, DeskOptions options, bool local)
    {
        NpgsqlConnectionStringBuilder? result = null;
        try
        {
            if (value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            {
                var uri = new Uri(value);
                var credentials = uri.UserInfo.Split(':', 2);
                result = new()
                {
                    Host = uri.Host,
                    Port = uri.IsDefaultPort ? 5432 : uri.Port,
                    Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
                    Username = Uri.UnescapeDataString(credentials[0]),
                    Password = credentials.Length == 2 ? Uri.UnescapeDataString(credentials[1]) : null
                };
                foreach (var pair in Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query))
                {
                    if (string.Equals(pair.Key, "sslmode", StringComparison.OrdinalIgnoreCase))
                        result.SslMode = Enum.Parse<SslMode>(pair.Value.ToString().Replace("-", "", StringComparison.Ordinal), true);
                    else if (string.Equals(pair.Key, "connect_timeout", StringComparison.OrdinalIgnoreCase))
                        result.Timeout = int.Parse(pair.Value.ToString(), System.Globalization.CultureInfo.InvariantCulture);
                    else throw new FormatException("Unsupported PostgreSQL URI option.");
                }
            }
            else result = new(value);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            // The parser's exception can include credentials. Report only the setting name below.
            result = null;
        }
        if (result is null) throw new InvalidOperationException("SIGNAL_DESK_CONNECTION must be a valid PostgreSQL connection string or URI.");
        if (!string.IsNullOrWhiteSpace(options.DatabaseHost)) result.Host = options.DatabaseHost;
        if (string.IsNullOrWhiteSpace(result.Host) || string.IsNullOrWhiteSpace(result.Database) || string.IsNullOrWhiteSpace(result.Username))
            throw new InvalidOperationException("PostgreSQL host, database, and username are required.");
        if (!local) result.SslMode = SslMode.VerifyFull;
        result.Timeout = Math.Max(40, result.Timeout);
        result.MaxPoolSize = Math.Min(5, result.MaxPoolSize);
        result.MinPoolSize = 0;
        result.ConnectionLifetime = 600;
        result.ConnectionIdleLifetime = 300;
        result.IncludeErrorDetail = false;
        result.LogParameters = false;
        result.PersistSecurityInfo = false;
        result.ApplicationName = "SignalDesk.Api";
        return result;
    }

    public static NpgsqlDataSource CreateDataSource(string value, DeskOptions options, bool local)
    {
        var builder = new NpgsqlDataSourceBuilder(Parse(value, options, local).ConnectionString);
        if (!string.IsNullOrWhiteSpace(options.DatabaseTlsServerName))
        {
            if (Uri.CheckHostName(options.DatabaseTlsServerName) != UriHostNameType.Dns)
                throw new InvalidOperationException("Desk:DatabaseTlsServerName must be a DNS hostname.");
            builder.UseSslClientAuthenticationOptionsCallback(ssl => ssl.TargetHost = options.DatabaseTlsServerName);
        }
        return builder.Build();
    }
}
