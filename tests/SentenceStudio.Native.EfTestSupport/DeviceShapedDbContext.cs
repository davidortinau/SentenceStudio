using System.Data.Common;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;

namespace SentenceStudio.Native;

/// <summary>
/// The EF fixture's context, failing a write the way the device stores do. A device write that
/// SQLite refuses surfaces as the provider's <see cref="DbException"/>; EF wraps the same failure in
/// <see cref="DbUpdateException"/>, which no client catches.
/// </summary>
public sealed class DeviceShapedDbContext(DbContextOptions<ApplicationDbContext> options)
    : ApplicationDbContext(options)
{
    /// <summary>Registers <see cref="ApplicationDbContext"/> as this context, after AddDbContext.</summary>
    /// <param name="open">Counts the contexts in use, when given.</param>
    public static IServiceCollection Replace(IServiceCollection services, OpenCount? open = null) =>
        services.AddScoped<ApplicationDbContext>(sp =>
        {
            var context = new DeviceShapedDbContext(sp.GetRequiredService<DbContextOptions<ApplicationDbContext>>()) { _open = open };
            open?.Opened();
            return context;
        });

    private OpenCount? _open;

    public override void Dispose()
    {
        base.Dispose();
        Interlocked.Exchange(ref _open, null)?.Closed();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Interlocked.Exchange(ref _open, null)?.Closed();
    }

    /// <summary>How many contexts are in use, for a fixture that deletes their database.</summary>
    public sealed class OpenCount
    {
        private int _open;

        internal void Opened() => Interlocked.Increment(ref _open);
        internal void Closed() => Interlocked.Decrement(ref _open);
        public bool WaitUntilClosed(TimeSpan limit) => SpinWait.SpinUntil(() => Volatile.Read(ref _open) == 0, limit);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException inner)
        {
            ExceptionDispatchInfo.Throw(inner);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException inner)
        {
            ExceptionDispatchInfo.Throw(inner);
            throw;
        }
    }
}
