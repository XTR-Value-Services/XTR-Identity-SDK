using XTR.Identity;
using XTR.Identity.BlazorWebAssembly;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using WasmSample;

WebAssemblyHostBuilder Builder = WebAssemblyHostBuilder.CreateDefault(args);
Builder.RootComponents.Add<App>("#app");
Builder.RootComponents.Add<HeadOutlet>("head::after");
Builder.Services.AddXtrIdentity(Options =>
{
    if (!Enum.TryParse(Builder.Configuration["XtrIdentity:Provider"], out IdentityProvider Provider)
        || Provider is not (IdentityProvider.MCS or IdentityProvider.XTR))
    {
        throw new InvalidOperationException("Set XtrIdentity:Provider to MCS or XTR at startup.");
    }
    Options.Provider = Provider;
    Options.ClientId = Builder.Configuration["XtrIdentity:ClientId"]
        ?? throw new InvalidOperationException("Configure the assigned public client ID in wwwroot/appsettings.json.");
    XTR.Identity.Examples.CombinedSample.Configure(Options, Builder.Configuration["XtrIdentity:EnableValuation"]);
});
await Builder.Build().RunAsync();
