using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SentenceStudio.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDataServices(this IServiceCollection services, string databasePath)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
        {
            options.UseSqlite($"Data Source={databasePath}");
            
            // Suppress PendingModelChangesWarning so MigrateAsync() can apply
            // pending migrations without throwing on model/snapshot mismatch.
            options.ConfigureWarnings(w =>
                // code-rules: allow pending-model-changes (SqliteMigrationApplicationTests asserts the SQLite model has no pending changes)
                w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));

        });
        return services;
    }
}
