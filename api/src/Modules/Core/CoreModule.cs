using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Core.Numbering;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Notifications;

namespace Platform.Modules.Core;

public sealed class CoreModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<INumberGenerator, NumberGenerator>();
        services.AddScoped<Services.DocumentPeriods>();
        services.AddMemoryCache();
        services.AddScoped<Subscriptions.SubscriptionService>();
        services.AddSingleton<Attachments.IFileStore, Attachments.LocalFileStore>();

        services.Configure<Email.EmailOptions>(configuration.GetSection(Email.EmailOptions.Section));
        services.AddScoped<IEmailOutbox, Email.EmailOutbox>();
        services.AddSingleton<Messaging.SecretProtector>();
        services.AddSingleton<Messaging.SmtpTransport>();
        services.AddScoped<Messaging.MessagingService>();
        services.AddHttpClient<Messaging.IWhatsAppClient, Messaging.MetaWhatsAppClient>(http => http.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<Email.EmailDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<Email.EmailDispatcher>());
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        CoreEndpoints.Map(api);
        BankAccountEndpoints.Map(api);
        CompanyLogoEndpoints.Map(api);
        PlatformEndpoints.Map(api);
        Messaging.MessagingEndpoints.Map(api);
        Attachments.AttachmentEndpoints.Map(api);
        Subscriptions.SubscriptionEndpoints.Map(api);
    }
}
