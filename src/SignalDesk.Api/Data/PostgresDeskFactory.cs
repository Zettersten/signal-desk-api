using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Data;

public sealed class PostgresDeskFactory(IDbContextFactory<PostgresDeskDb> factory) : IDbContextFactory<DeskDb>
{
    public DeskDb CreateDbContext() => factory.CreateDbContext();
    public async Task<DeskDb> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        await factory.CreateDbContextAsync(cancellationToken);
}
