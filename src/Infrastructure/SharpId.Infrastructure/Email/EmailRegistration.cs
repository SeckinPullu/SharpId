using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Email;

namespace SharpId.Infrastructure.Email;

public static class EmailRegistration
{
    /// <summary>Registers <see cref="IEmailSender"/> over an in-memory queue that a background service sends through SMTP.</summary>
    public static IServiceCollection AddEmail(this IServiceCollection services)
    {
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<EmailQueue>());
        services.AddSingleton<AccountEmailTemplates>();
        services.AddSingleton<IEmailTransport, SmtpEmailSender>();
        services.AddHostedService<EmailDeliveryService>();

        return services;
    }
}
