namespace XboxDonglePower.Options;

/// <summary>Service / automation settings (appsettings.json section <c>XboxDongle</c>).</summary>
public sealed class XboxDongleOptions
{
    public const string SectionName = "XboxDongle";

    /// <summary>Run registry + powercfg apply once when the service starts.</summary>
    public bool ApplyOnServiceStart { get; set; } = true;

    public bool SkipPowerPlan { get; set; }
    public bool SkipAncestors { get; set; }

    /// <summary>Match CLI <c>--all-power-plans</c>.</summary>
    public bool AllPowerPlans { get; set; } = true;

    /// <summary>Match CLI <c>--pci-aspm-off</c>.</summary>
    public bool PciAspmOff { get; set; } = true;

    /// <summary>Skip machine-wide <c>HKLM\SYSTEM\CurrentControlSet\Services\USB*</c> (match CLI <c>--skip-global-usb</c>).</summary>
    public bool SkipGlobalUsbRegistry { get; set; }

    /// <summary>Listen for system resume and run <c>pnputil /restart-device</c> after a short delay.</summary>
    public bool RestartOnResume { get; set; } = true;

    /// <summary>Delay before restart so USB stack finishes resuming (milliseconds).</summary>
    public int ResumeDebounceMilliseconds { get; set; } = 4000;

    /// <summary>Verbose SetupDi / pnputil output (log + console).</summary>
    public bool VerboseApply { get; set; }
}
