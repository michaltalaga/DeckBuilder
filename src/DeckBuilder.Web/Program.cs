using DeckBuilder.Web;
using DeckBuilder.Web.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomCenter;
    config.SnackbarConfiguration.VisibleStateDuration = 2500;
    config.SnackbarConfiguration.ShowCloseIcon = false;
});
builder.Services.AddSingleton<AppState>();
builder.Services.AddSingleton<UiText>();
builder.Services.AddScoped<BrowserServices>();
builder.Services.AddScoped<IAppStorage, JsAppStorage>();
builder.Services.AddScoped<IndexClient>();
builder.Services.AddScoped<DeckWorkflow>();
builder.Services.AddScoped<AuthService>();

await builder.Build().RunAsync();
