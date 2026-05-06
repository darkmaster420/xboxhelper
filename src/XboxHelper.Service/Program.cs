using XboxHelper.Service;
using XboxHelper.Service.Controller;
using XboxHelper.Service.Focus;
using XboxHelper.Service.Keyboard;
using XboxHelper.Service.Options;

var builder = Host.CreateApplicationBuilder(args);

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
