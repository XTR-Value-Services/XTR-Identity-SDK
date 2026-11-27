using Customer.Authentication;
using Customer.Authentication.BlazorServer;
using ServerSample.Components;

WebApplicationBuilder Builder = WebApplication.CreateBuilder(args);
Builder.Services.AddRazorComponents().AddInteractiveServerComponents();
Builder.Services.AddCustomerAuthentication(Options =>
{
    if (!Enum.TryParse(Builder.Configuration["CustomerAuthentication:Provider"], out CustomerProvider Provider)
        || Provider is not (CustomerProvider.MCS or CustomerProvider.XTR))
    {
        throw new InvalidOperationException("Set CustomerAuthentication:Provider to MCS or XTR at startup.");
    }
    Options.Provider = Provider;
    Options.ClientId = Builder.Configuration["CustomerAuthentication:ClientId"]
        ?? throw new InvalidOperationException("Set CustomerAuthentication__ClientId to your approved public client ID.");
    Customer.Authentication.Examples.CombinedSample.Configure(Options, Builder.Configuration["CustomerAuthentication:EnableValuation"]);
});
WebApplication App = Builder.Build();
App.UseHttpsRedirection();
App.UseAuthentication();
App.UseAuthorization();
App.UseAntiforgery();
App.MapStaticAssets();
App.MapCustomerAuthentication();
App.MapRazorComponents<App>().AddInteractiveServerRenderMode();
App.Run();
