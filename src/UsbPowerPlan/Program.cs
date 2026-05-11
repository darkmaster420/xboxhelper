using System.Diagnostics;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace UsbPowerPlan;

internal static class Program
{
    // Power Options → USB settings → USB selective suspend (Windows 10/11).
    private const string SubgroupUsb = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string SettingUsbSelectiveSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";
    private const string ValueDisabled = "0";

    private static int Main(string[] args)
    {
        var allPlans = args.Any(a => string.Equals(a, "--all-plans", StringComparison.OrdinalIgnoreCase));
        var dryRun = args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
        var skipWakeArm = args.Any(a => string.Equals(a, "--skip-wake-arm", StringComparison.OrdinalIgnoreCase));
        var skipUsbRegistry = args.Any(a => string.Equals(a, "--skip-usb-registry", StringComparison.OrdinalIgnoreCase));
        var verbose = args.Any(a => string.Equals(a, "--verbose", StringComparison.OrdinalIgnoreCase));

        if (args.Any(a => string.Equals(a, "--help", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(a, "-h", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine("""
                UsbPowerPlan — USB power plan + wake arm for the Xbox Wireless Adapter.

                  (no args)        USB selective suspend off; registry on USB controllers/hubs + dongle;
                                   then powercfg wake-arm for the dongle (wake_armed before/after)
                  --all-plans      USB selective suspend off on every power scheme
                  --skip-wake-arm     Only change the power plan (no deviceenablewake)
                  --skip-usb-registry Skip SetupDi registry tweaks on USB controllers / dongle
                  --dry-run           Print powercfg + registry actions only
                  --diagnose          Print wake/USB powercfg snapshot only (no writes; compare two PCs)
                  --verbose           Extra diagnostics
                  --help              This text

                Run elevated (Run as administrator) for registry, device wake, and usually for plan writes.

                After a successful real run (not --dry-run), restart the PC once so settings fully apply,
                then check Device Manager (see messages at the end).
                """);
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--diagnose", StringComparison.OrdinalIgnoreCase)))
        {
            WakeUsbDiagnose.Run();
            return 0;
        }

        if (!IsAdministrator())
        {
            Console.WriteLine("Note: not running as Administrator. If commands fail, use an elevated prompt.");
        }

        var schemes = allPlans ? EnumeratePowerSchemeGuids().ToArray() : [ResolveActiveSchemeGuid()];
        if (schemes.Length == 0)
        {
            schemes = ["SCHEME_CURRENT"];
        }

        var ok = false;
        foreach (var scheme in schemes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (dryRun)
            {
                Console.WriteLine(
                    $"[dry-run] powercfg /setacvalueindex {scheme} {SubgroupUsb} {SettingUsbSelectiveSuspend} {ValueDisabled}");
                Console.WriteLine(
                    $"[dry-run] powercfg /setdcvalueindex {scheme} {SubgroupUsb} {SettingUsbSelectiveSuspend} {ValueDisabled}");
                ok = true;
                continue;
            }

            if (RunPowerCfg("setacvalueindex", scheme, SubgroupUsb, SettingUsbSelectiveSuspend, ValueDisabled) != 0)
            {
                Console.Error.WriteLine($"Failed: set AC USB selective suspend for scheme {scheme}");
                continue;
            }

            if (RunPowerCfg("setdcvalueindex", scheme, SubgroupUsb, SettingUsbSelectiveSuspend, ValueDisabled) != 0)
            {
                Console.Error.WriteLine($"Failed: set DC USB selective suspend for scheme {scheme}");
                continue;
            }

            Console.WriteLine($"USB selective suspend → Disabled (AC + DC) for scheme {scheme}");
            ok = true;
        }

        if (!dryRun && ok)
        {
            _ = RunPowerCfg("setactive", "SCHEME_CURRENT");
            Console.WriteLine("Refreshed active plan (setactive SCHEME_CURRENT).");
        }

        if (!ok)
        {
            return 1;
        }

        if (!skipUsbRegistry)
        {
            Console.WriteLine();
            Console.WriteLine("USB devices (SetupDi registry): host controllers, root hubs, Xbox wireless dongle …");
            UsbRegistryPower.Apply(dryRun, verbose);
        }

        if (skipWakeArm)
        {
            PrintRebootReminder(dryRun, ok);
            PrintDeviceManagerChecklist(dryRun, ok);
            return 0;
        }

        var wakeCode = XboxWakeArm.TryArmXboxWirelessAdapter(dryRun, verbose);
        var exitCode = wakeCode != 0 ? wakeCode : 0;
        PrintRebootReminder(dryRun, ok);
        PrintDeviceManagerChecklist(dryRun, ok);
        return exitCode;
    }

    /// <summary>Power / USB stack picks up everything most reliably after one restart.</summary>
    private static void PrintRebootReminder(bool dryRun, bool usbPlanOk)
    {
        if (dryRun || !usbPlanOk)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine("Restart your computer once so power and wake settings apply fully, then test sleep/wake.");
    }

    private static void PrintDeviceManagerChecklist(bool dryRun, bool usbPlanOk)
    {
        if (dryRun || !usbPlanOk)
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine(
            """
            Device Manager — please verify after restart (this tool sets these in registry when elevated):

              • Xbox Wireless Adapter for Windows (under Network adapters or Universal Serial Bus):
                  Properties → Power Management
                  – “Allow this device to wake the computer” should be checked (if shown).
                  – “Allow the computer to turn off this device to save power” should be unchecked.

              • Universal Serial Bus controllers — each “USB Host Controller”, “USB Root Hub”, “xHCI …” (and similar):
                  Properties → Power Management
                  – “Allow the computer to turn off this device to save power” should be unchecked.

            If any box is still wrong, toggle it once and OK; then sleep-test again.
            """);
    }

    internal static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveActiveSchemeGuid()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/getactivescheme");
            using var p = Process.Start(psi);
            if (p is null)
            {
                return "SCHEME_CURRENT";
            }

            var line = p.StandardOutput.ReadLine();
            p.WaitForExit();
            if (string.IsNullOrEmpty(line))
            {
                return "SCHEME_CURRENT";
            }

            var m = Regex.Match(line, @"([a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12})");
            return m.Success ? m.Groups[1].Value : "SCHEME_CURRENT";
        }
        catch
        {
            return "SCHEME_CURRENT";
        }
    }

    private static IEnumerable<string> EnumeratePowerSchemeGuids()
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("/list");
        using var p = Process.Start(psi);
        if (p is null)
        {
            yield break;
        }

        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        var re = new Regex(@"Power Scheme GUID:\s*([a-fA-F0-9-]+)", RegexOptions.Compiled);
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = re.Match(line);
            if (m.Success)
            {
                yield return m.Groups[1].Value;
            }
        }
    }

    private static int RunPowerCfg(params string[] arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi);
        if (p is null)
        {
            return -1;
        }

        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 && err.Length > 0)
        {
            Console.Error.WriteLine(err.Trim());
        }

        return p.ExitCode;
    }
}
