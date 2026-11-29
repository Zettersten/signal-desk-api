using Npgsql;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Tests;

public sealed class PostgresConnectionTests
{
    [Fact]
    public void Uri_credentials_are_decoded_and_public_routing_preserves_tls_verification()
    {
        var connection = PostgresConnection.Parse("postgresql://user:p%3Ass%3Bword@private.example:5432/fly-db?sslmode=require",
            new() { DatabaseHost = "public.example" }, local: false);
        Assert.Equal("public.example", connection.Host);
        Assert.Equal("p:ss;word", connection.Password);
        Assert.Equal("fly-db", connection.Database);
        Assert.Equal(SslMode.VerifyFull, connection.SslMode);
        Assert.Equal(5, connection.MaxPoolSize);
        Assert.Equal(40, connection.Timeout);
    }

    [Theory]
    [InlineData("postgresql://user:secret@private.example/db?unsupported=true")]
    [InlineData("Host=private.example;Password=secret;Invalid=secret")]
    public void Invalid_configuration_errors_do_not_expose_credentials(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => PostgresConnection.Parse(value, new(), local: false));
        Assert.DoesNotContain("secret", error.ToString());
    }
}
