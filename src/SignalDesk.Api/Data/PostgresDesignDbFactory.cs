using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SignalDesk.Api.Data;

public sealed class PostgresDesignDbFactory : IDesignTimeDbContextFactory<PostgresDeskDb>
{
    public PostgresDeskDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<PostgresDeskDb>()
        .UseNpgsql("Host=localhost;Database=signal_desk_design").Options);
}
