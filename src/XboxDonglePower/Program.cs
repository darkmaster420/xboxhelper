using XboxDonglePower.Usb;

if (args.Any(a => string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine("""
        XboxDonglePower — keep the Xbox Wireless Adapter for Windows from being USB power-managed.

        1) Device registry (SetupDi): EnhancedPowerManagementEnabled, AllowIdleIrpInD3,
           SelectiveSuspendEnabled → 0 on the dongle and USB parents (root hub, etc.);
           DisableSelectiveSuspend → 1 on USB nodes (hub path).
        2) Driver software key (SetupDi DIREG_DRV): PnPCapabilities = 24 — same effect as clearing
           “Allow the computer to turn off this device to save power” for the adapter (NDIS / Device Manager).
        3) powercfg: USB selective suspend → Disabled on the active plan (or all plans with --all-power-plans);
           optional --pci-aspm-off sets PCI Express Link State → Off (helps some xHCI paths on battery).
        4) Optional: pnputil /restart-device — if the dongle stays on but the controller drops link after sleep,
           restarting the device stack often fixes it; use --restart-device after apply or --restart-only alone.

        Applying changes requires Administrator.

          (no args)           Apply device registry + power plan USB selective suspend (active plan)
          --dry-run           Show matches only; no writes
          --verbose           Very noisy device listing / powercfg output
          --skip-power-plan   Only write device registry; do not run powercfg
          --skip-ancestors    Only tweak the adapter node (not USB parent chain)
          --all-power-plans   Disable USB selective suspend on every plan (laptops often resume on a different plan)
          --pci-aspm-off      Set PCI Express Link State Power Management → Off (AC+DC); try if sleep still drops USB
          --restart-device    After applying registry/power settings, run pnputil /restart-device on the dongle
                              (full driver stack restart — often fixes “controller disconnected” after sleep)
          --restart-only      Only restart the dongle (no registry or powercfg). Run elevated after wake if needed.
        """);
    return;
}

var dryRun = args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
var verbose = args.Any(a => string.Equals(a, "--verbose", StringComparison.OrdinalIgnoreCase));
var skipPowerPlan = args.Any(a => string.Equals(a, "--skip-power-plan", StringComparison.OrdinalIgnoreCase));
var skipAncestors = args.Any(a => string.Equals(a, "--skip-ancestors", StringComparison.OrdinalIgnoreCase));
var allPowerPlans = args.Any(a => string.Equals(a, "--all-power-plans", StringComparison.OrdinalIgnoreCase));
var pciAspmOff = args.Any(a => string.Equals(a, "--pci-aspm-off", StringComparison.OrdinalIgnoreCase));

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
    pciAspmOff);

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
