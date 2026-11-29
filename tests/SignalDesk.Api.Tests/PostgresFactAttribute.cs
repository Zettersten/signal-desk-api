using System.Runtime.CompilerServices;

namespace SignalDesk.Api.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SIGNAL_DESK_TEST_POSTGRES")))
            Skip = "Set SIGNAL_DESK_TEST_POSTGRES to an isolated PostgreSQL test server.";
    }
}
