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
    public static IServiceCollection Replace(IServiceCollection services) =>
        services.AddScoped<ApplicationDbContext>(sp =>
            new DeviceShapedDbContext(sp.GetRequiredService<DbContextOptions<ApplicationDbContext>>()));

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
