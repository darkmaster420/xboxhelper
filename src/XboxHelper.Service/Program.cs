using XboxHelper.Service;
using XboxHelper.Service.Controller;
using XboxHelper.Service.Focus;
using XboxHelper.Service.Keyboard;
using XboxHelper.Service.Options;
using XboxHelper.Service.ServiceManagement;

var builder = Host.CreateApplicationBuilder(args);

var serviceCliExitCode = await ServiceCli.HandleIfRequestedAsync(args);
if (serviceCliExitCode != int.MinValue)
{
    Environment.ExitCode = serviceCliExitCode;
    return;
}

builder.Services.Configure<XboxHelperOptions>(
    builder.Configuration.GetSection(XboxHelperOptions.SectionName));

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "XboxHelperService";
});

builder.Services.AddSingleton<ITextInputFocusMonitor, DesktopTextInputFocusMonitor>();
builder.Services.AddSingleton<IXboxControllerMonitor, XInputControllerMonitor>();
builder.Services.AddSingleton<ITouchKeyboardLauncher, TabTipKeyboardLauncher>();
builder.Services.AddHostedService<ControllerServiceWorker>();

var host = builder.Build();
await host.RunAsync();
