using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Data;

public sealed class UnavailableDeskFactory : IDbContextFactory<DeskDb>
{
    public DeskDb CreateDbContext() => throw new InvalidOperationException("Hosted persistence is not configured.");
}
