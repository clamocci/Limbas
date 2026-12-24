// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // La stringa si legge quando serve, non qui: i test possono sostituirla dopo.
        services.AddDbContext<LimbasDb>((sp, o) =>
        {
            var cs = sp.GetRequiredService<IConfiguration>().GetConnectionString("LimbasDb")
                     ?? throw new InvalidOperationException("Manca ConnectionStrings:LimbasDb.");
            o.UseNpgsql(cs, n => n.MigrationsHistoryTable("__ef_migrations", LimbasDb.Schema));
        });
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<SourceImporter>();
        services.AddScoped<WordLoader>();
        services.AddScoped<CourseLoader>();
        services.AddScoped<CultureLoader>();
        services.AddScoped<CatalogBuilder>();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<AuthService>();
        services.AddSingleton<SocialConfig>();
        services.AddHttpClient(OidcClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<OidcClient>();
        services.AddScoped<SocialLoginService>();
        services.AddHostedService<CleanupService>();
        services.AddSingleton<AudioStore>();
        services.AddSingleton<AudioConverter>();
        services.AddSingleton<Images.AvatarStore>();
        services.AddSingleton<Images.AvatarConverter>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IContactMailSender, SmtpEmailSender>();
        return services;
    }
}
