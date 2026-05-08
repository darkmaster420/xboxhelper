using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using XboxDonglePower.Options;
using XboxDonglePower.Service;
using XboxDonglePower.Usb;

if (args.Any(a => string.Equals(a, "--install-service", StringComparison.OrdinalIgnoreCase)))
{
    Environment.ExitCode = ServiceSetup.Install();
    return;
}

if (args.Any(a => string.Equals(a, "--uninstall-service", StringComparison.OrdinalIgnoreCase)))
{
    var purge = args.Any(a => string.Equals(a, "--purge", StringComparison.OrdinalIgnoreCase));
    Environment.ExitCode = ServiceSetup.Uninstall(purge);
    return;
}

if (args.Any(a => string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)))
{
    PrintHelp();
    return;
}

var runAsService = args.Any(a => string.Equals(a, "--service", StringComparison.OrdinalIgnoreCase))
    || WindowsServiceHelpers.IsWindowsService();

if (runAsService)
{
    await CreateServiceHost(args).RunAsync();
    return;
}

RunCli(args);
return;

static void PrintHelp()
{
    Console.WriteLine("""
        XboxDonglePower — keep the Xbox Wireless Adapter for Windows from being USB power-managed.

        1) Device registry (SetupDi): EnhancedPowerManagementEnabled, AllowIdleIrpInD3,
           SelectiveSuspendEnabled → 0 on the dongle and USB parents (root hub, etc.);
           on USB branches: DisableSelectiveSuspend → 1 and DeviceIdleEnabled → 0.
        2) Driver software key (SetupDi DIREG_DRV): PnPCapabilities = 24 — same effect as clearing
           “Allow the computer to turn off this device to save power” for the adapter and for PCI USB xHCI parents.
        3) powercfg: USB selective suspend → Disabled on the active plan (or all plans with --all-power-plans);
           optional --pci-aspm-off sets PCI Express Link State → Off (helps some xHCI paths on battery).
        4) Optional: pnputil /restart-device — if the dongle stays on but the controller drops link after sleep,
           restarting the device stack often fixes it; use --restart-device after apply or --restart-only alone.

        Windows Service — production:
          XboxDonglePower.exe --install-service   (elevated) copy to Program Files, register & start service
          XboxDonglePower.exe --uninstall-service [--purge]  remove service; --purge deletes install folder

        Windows Service (manual / dev):
          XboxDonglePower.exe --service
          Uses appsettings.json beside the exe: apply on start, restart adapter after system resume (debounced).

        Applying one-shot CLI changes requires Administrator.

          (no args)           Apply device registry + power plan USB selective suspend (active plan)
          --dry-run           Show matches only; no writes
          --verbose           Very noisy device listing / powercfg output
          --skip-power-plan   Only write device registry; do not run powercfg
          --skip-ancestors    Only tweak the adapter node (not USB parent chain)
          --all-power-plans   Disable USB selective suspend on every plan (laptops often resume on a different plan)
          --pci-aspm-off      Set PCI Express Link State Power Management → Off (AC+DC); try if sleep still drops USB
          --skip-global-usb   Do not set HKLM … Services \ USB / USBHUB3 / USBD DisableSelectiveSuspend (machine-wide)
          --restart-device    After applying registry/power settings, run pnputil /restart-device on the dongle
          --restart-only      Only restart the dongle (no registry or powercfg). Run elevated after wake if needed.
          --install-service   (elevated) Install to Program Files + register service (single-file friendly)
          --uninstall-service Uninstall service; add --purge to delete Program Files folder
          --service           Run as Windows Service (normally started by SCM; do not use manually unless debugging)
        """);
}

static IHost CreateServiceHost(string[] args)
{
    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddWindowsService(o => o.ServiceName = ServiceSetup.ServiceName);
    builder.Services.Configure<XboxDongleOptions>(builder.Configuration.GetSection(XboxDongleOptions.SectionName));
    builder.Services.AddHostedService<XboxDongleWorker>();
    builder.Logging.AddEventLog(c =>
    {
        c.SourceName = "XboxDonglePower";
        c.LogName = "Application";
    });
    return builder.Build();
}

static void RunCli(string[] args)
{
    var dryRun = args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
    var verbose = args.Any(a => string.Equals(a, "--verbose", StringComparison.OrdinalIgnoreCase));
    var skipPowerPlan = args.Any(a => string.Equals(a, "--skip-power-plan", StringComparison.OrdinalIgnoreCase));
    var skipAncestors = args.Any(a => string.Equals(a, "--skip-ancestors", StringComparison.OrdinalIgnoreCase));
    var allPowerPlans = args.Any(a => string.Equals(a, "--all-power-plans", StringComparison.OrdinalIgnoreCase));
    var pciAspmOff = args.Any(a => string.Equals(a, "--pci-aspm-off", StringComparison.OrdinalIgnoreCase));
    var skipGlobalUsb = args.Any(a => string.Equals(a, "--skip-global-usb", StringComparison.OrdinalIgnoreCase));

    var restartOnly = args.Any(a => string.Equals(a, "--restart-only", StringComparison.OrdinalIgnoreCase));
    var restartAfterApply = args.Any(a => string.Equals(a, "--restart-device", StringComparison.OrdinalIgnoreCase));

    if (restartOnly)
    {
        var ids = SetupDiPower.EnumerateMatchedXboxWirelessInstanceIds(verbose);
        Environment.ExitCode = PnpUtilRestart.RestartMatchedAdapters(ids, dryRun, verbose);
        return;
    }

    var code = SetupDiPower.ApplyDisableEnhancedPowerManagement(
        dryRun,
        verbose,
        skipPowerPlan,
        skipAncestors,
        allPowerPlans,
        pciAspmOff,
        skipGlobalUsb);

    Environment.ExitCode = code;
    if (code != 0)
    {
        return;
    }

    if (restartAfterApply)
    {
        var ids = SetupDiPower.EnumerateMatchedXboxWirelessInstanceIds(verbose);
        var restartCode = PnpUtilRestart.RestartMatchedAdapters(ids, dryRun, verbose);
        if (restartCode != 0)
        {
            Environment.ExitCode = restartCode;
        }
    }
}
