using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Sales.Services;
using Platform.Modules.Core.Attachments;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Sales;

public sealed class SalesModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<SalesPricing>();
        services.AddScoped<SalesLinks>();
        services.AddScoped<QuoteService>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<ReceiptService>();
        services.AddScoped<CreditNoteService>();
        services.AddScoped<RecurringInvoiceService>();
        services.AddSingleton<RecurringInvoiceJob>();
        services.AddHostedService(sp => sp.GetRequiredService<RecurringInvoiceJob>());
        string[] orders = [Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage];
        services.AddAttachmentRule("Quote", [Permissions.Sales.View, .. orders], orders);
        services.AddAttachmentRule("DeliveryChallan", [Permissions.Sales.View, .. orders], orders);
        services.AddAttachmentRule("EwayBill", [Permissions.Sales.View, .. orders], orders);
        services.AddAttachmentRule("CustomerOrder", [Permissions.Sales.View, Permissions.Sales.OrdersManage], [Permissions.Sales.OrdersManage]);
        services.AddAttachmentRule("Invoice", [Permissions.Sales.View, Permissions.Sales.InvoicesManage], [Permissions.Sales.InvoicesManage]);
        services.AddAttachmentRule("CreditNote", [Permissions.Sales.View, Permissions.Sales.InvoicesManage], [Permissions.Sales.InvoicesManage]);
        services.AddAttachmentRule("Receipt", [Permissions.Sales.View, Permissions.Sales.ReceiptsManage], [Permissions.Sales.ReceiptsManage]);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        QuoteEndpoints.Map(api);
        OrderEndpoints.Map(api);
        ChallanEndpoints.Map(api);
        EwayBillEndpoints.Map(api);
        SalesEndpoints.Map(api);
        InvoiceSendEndpoints.Map(api);
        RecurringEndpoints.Map(api);
    }
}
