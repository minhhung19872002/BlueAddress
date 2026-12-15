using BlueAddress.Infrastructure.Persistence;

namespace BlueAddress.Infrastructure.Seed;

/// <summary>Demo data (SPEC §16). Implemented in phase 2–3.</summary>
public class DemoSeeder(AppDbContext db)
{
    public Task SeedIfEmptyAsync(CancellationToken ct = default) => Task.CompletedTask;
}
