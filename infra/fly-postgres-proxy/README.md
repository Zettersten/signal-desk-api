# Fly Managed Postgres public connection

This TCP proxy provides the public database connection path for Azure App Service. Deployment, authenticated external Npgsql connectivity, and Azure-origin reads/writes were verified on **2026-11-29**, including collection, reviewed publication, a grounded brief, and persistence through restarts.

| Resource | Value |
| --- | --- |
| Managed cluster | `he-ai-poc-test` |
| Cluster ID | `zp2wjrem315odn4q` |
| Region / plan | `iad` / Developer (`dev-256`) |
| Database | `fly-db` |
| Proxy app | `signal-desk-db-proxy` |
| Public endpoint | `signal-desk-db-proxy.fly.dev:5432` |
| Dedicated IPv4 | `168.220.88.209` |
| Database TLS hostname | `direct.zp2wjrem315odn4q.flympg.net` |

## Connection path

```text
Azure / external PostgreSQL client
  -> signal-desk-db-proxy.fly.dev:5432 (168.220.88.209)
  -> Fly TCP service -> HAProxy in iad
  -> direct.zp2wjrem315odn4q.flympg.net:5432
```

HAProxy forwards PostgreSQL bytes, including TLS negotiation and authentication. It holds no database credentials. TLS is negotiated between the client and Fly's managed database endpoint. The listener accepts PostgreSQL SSL negotiation and cancellation packets, and rejects unencrypted login packets. Fly's internal DNS is refreshed to follow database address changes.

Managed Postgres does not have an app to which `fly ips allocate-v4` can assign a public address. The dedicated address belongs to the proxy app. It costs **$2/month**, plus the proxy Machine and applicable traffic charges. The proxy runs one shared CPU / 256 MB Machine continuously.

The Developer database plan has **20 total client connections** and no PgBouncer. Keep the API pool small; the configuration below starts at five. The proxy accepts at most 18 simultaneous connections, leaving capacity for direct administration. Its idle timeout is 15 minutes. Database auto-pause can add up to 25 seconds to a new connection, so use at least a 30-second connection timeout.

## Npgsql connection

The API reads Azure's `SIGNAL_DESK_CONNECTION` app setting as a PostgreSQL URI or Npgsql connection string. `Desk__DatabaseHost=signal-desk-db-proxy.fly.dev` overrides the private connection hostname while preserving credentials. `Desk__DatabaseTlsServerName=direct.zp2wjrem315odn4q.flympg.net` selects the database's TLS hostname. This equivalent connection string is a template, with placeholders for the credentials:

```text
Host=signal-desk-db-proxy.fly.dev;Port=5432;Database=fly-db;Username=<database-user>;Password=<database-password>;SSL Mode=VerifyFull;Timeout=40;Maximum Pool Size=5;Connection Lifetime=600;Connection Idle Lifetime=300
```

The database certificate covers `*.zp2wjrem315odn4q.flympg.net`. Configure the TLS server name separately from the TCP endpoint so full hostname validation succeeds:

```csharp
var builder = new NpgsqlDataSourceBuilder(connectionString);
builder.UseSslClientAuthenticationOptionsCallback(options =>
    options.TargetHost = "direct.zp2wjrem315odn4q.flympg.net");
await using var dataSource = builder.Build();
await using var connection = await dataSource.OpenConnectionAsync();
```

This exact approach was tested with Npgsql **11.0.0**: authentication succeeded and `SELECT 1, current_database(), current_setting('server_version')` returned `1`, `fly-db`, and PostgreSQL `18.7`. Query cancellation succeeded and the connection remained usable. Separate checks verified the certificate chain/hostname, TLS 1.3 with PostgreSQL ALPN, and rejection of a non-TLS login packet.

The API includes the Npgsql EF provider, PostgreSQL migrations, and hosted startup integration described in [the Azure checklist](../../AZURE_CHECKLIST.md). Set `Desk__DatabaseProvider=Postgres` and initialize the intended dataset before serving traffic.

### psql

libpq supports separate routing and certificate hostnames through `hostaddr` and `host`. This prompts for the existing database user's password:

```sh
psql "host=direct.zp2wjrem315odn4q.flympg.net hostaddr=168.220.88.209 port=5432 dbname=fly-db user=<database-user> sslmode=verify-full sslrootcert=system connect_timeout=40" -W -c 'SELECT 1;'
```

### TLS-only verification

```sh
openssl s_client -starttls postgres \
  -connect signal-desk-db-proxy.fly.dev:5432 \
  -servername direct.zp2wjrem315odn4q.flympg.net \
  -verify_hostname direct.zp2wjrem315odn4q.flympg.net \
  -verify_return_error -alpn postgresql </dev/null
```

Raw TCP is intentional. During setup, Fly's `pg_tls` handler rejected the `postgresql` ALPN identifier used by modern clients, and the platform rejected configuring that ALPN value. Passthrough preserves the database's own TLS handshake and certificate.

## Deploy and inspect

The app and dedicated IPv4 already exist. From this directory:

```sh
fly config validate --strict --config fly.toml
fly deploy --config fly.toml --app signal-desk-db-proxy --remote-only --ha=false --no-public-ips --yes
fly services list --app signal-desk-db-proxy
fly ips list --app signal-desk-db-proxy
fly logs --app signal-desk-db-proxy --no-tail
```

For a new environment, create the proxy app in the database's organization, change the app name/region/database hostname in these files, and allocate a dedicated IPv4 before deployment:

```sh
fly apps create <proxy-app> --org <database-organization>
fly ips allocate-v4 --app <proxy-app>
```

`--no-public-ips` prevents deployment from allocating additional addresses. The CLI reported that no IP was present after deployment even though `fly ips list`, public DNS, and the external database query confirmed the assigned address was working.

## References

- [Managed Postgres connections](https://docs.fly.io/postgres/create-and-connect.md)
- [Fly's public proxy example](https://github.com/fly-apps/mpg-jump-proxy)
- [Developer plan connection and backup limits](https://docs.fly.io/postgres/developer-plan.md)
- [Npgsql connection parameters](https://www.npgsql.org/doc/connection-string-parameters.html)
