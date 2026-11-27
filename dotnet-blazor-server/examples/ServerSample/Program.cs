using XTR.Identity;
using XTR.Identity.BlazorServer;
using ServerSample.Components;

WebApplicationBuilder Builder = WebApplication.CreateBuilder(args);
Builder.Services.AddRazorComponents().AddInteractiveServerComponents();
Builder.Services.AddXtrIdentity(Options =>
{
    if (!Enum.TryParse(Builder.Configuration["XtrIdentity:Provider"], out IdentityProvider Provider)
        || Provider is not (IdentityProvider.MCS or IdentityProvider.XTR))
    {
        throw new InvalidOperationException("Set XtrIdentity:Provider to MCS or XTR at startup.");
    }
    Options.Provider = Provider;
    Options.ClientId = Builder.Configuration["XtrIdentity:ClientId"]
        ?? throw new InvalidOperationException("Set XtrIdentity__ClientId to your approved public client ID.");
    XTR.Identity.Examples.CombinedSample.Configure(Options, Builder.Configuration["XtrIdentity:EnableValuation"]);
});
WebApplication App = Builder.Build();
App.UseHttpsRedirection();
App.UseAuthentication();
App.UseAuthorization();
App.UseAntiforgery();
App.MapStaticAssets();
App.MapXtrIdentity();
App.MapRazorComponents<App>().AddInteractiveServerRenderMode();
App.Run();
