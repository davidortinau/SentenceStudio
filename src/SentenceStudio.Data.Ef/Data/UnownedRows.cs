namespace SentenceStudio.Data;

public static class UnownedRows
{
    /// <summary>
    /// Rows saved before their table had an owner (a null owner) stay visible only on the client
    /// that holds them (D3): a device's own SQLite database shows them to its
    /// signed-in learner, the multi-tenant server's PostgreSQL never shows them to anyone. They
    /// never sync.
    /// </summary>
    public static bool Shown(ApplicationDbContext db) =>
        db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) != true;
}
