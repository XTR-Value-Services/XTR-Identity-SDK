using Customer.Authentication;
using Customer.Authentication.BlazorWebAssembly;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using WasmSample;

WebAssemblyHostBuilder Builder = WebAssemblyHostBuilder.CreateDefault(args);
Builder.RootComponents.Add<App>("#app");
Builder.RootComponents.Add<HeadOutlet>("head::after");
Builder.Services.AddCustomerWebAssemblyAuthentication(Options =>
{
    if (!Enum.TryParse(Builder.Configuration["CustomerAuthentication:Provider"], out CustomerProvider Provider)
        || Provider is not (CustomerProvider.MCS or CustomerProvider.XTR))
    {
        throw new InvalidOperationException("Set CustomerAuthentication:Provider to MCS or XTR at startup.");
    }
    Options.Provider = Provider;
    Options.ClientId = Builder.Configuration["CustomerAuthentication:ClientId"]
        ?? throw new InvalidOperationException("Configure the assigned public client ID in wwwroot/appsettings.json.");
    Customer.Authentication.Examples.CombinedSample.Configure(Options, Builder.Configuration["CustomerAuthentication:EnableValuation"]);
});
await Builder.Build().RunAsync();
