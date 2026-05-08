using System.Diagnostics;
using System.Text.RegularExpressions;

namespace XboxDonglePower.Usb;

/// <summary>
/// Disables USB selective suspend via <c>powercfg</c> (and optionally PCI Express Link State / ASPM),
/// in addition to per-device registry tweaks.
/// </summary>
public static class PowerPlanUsb
{
    private static readonly Regex PowerSchemeGuidLine = new(@"Power Scheme GUID:\s*([a-fA-F0-9-]+)", RegexOptions.Compiled);

    /// <summary>USB settings → USB selective suspend (Windows 10/11).</summary>
    private const string SubgroupUsbSettings = "2a737441-1930-4402-8d77-b2bebba308a3";

    private const string UsbSelectiveSuspendSetting = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    /// <summary>Value index 0 = Disabled for USB selective suspend and for PCI Link State Off.</summary>
    private const string ValueOff = "0";

    /// <summary>Subgroup PCI Express → Link State Power Management (ASPM).</summary>
    private const string SubgroupPciExpress = "501a4d13-42af-4429-9fd1-a8218c268e20";

    private const string PciLinkStateSetting = "ee12f906-d277-404b-b6da-e5fa1a576df5";

    public static void ApplyUsbAndOptionalPciTweaks(bool verbose, bool allPowerPlans, bool pciAspmOff)
    {
        var schemes = (allPowerPlans ? EnumeratePowerSchemeGuids() : (IEnumerable<string>)[GetActiveSchemeGuidOrPlaceholder()])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (schemes.Length == 0)
        {
            schemes = ["SCHEME_CURRENT"];
        }

        var usbOk = schemes.Any(s => TryDisableUsbSelectiveSuspendForScheme(s, verbose));

        if (usbOk)
        {
            Console.WriteLine(
                allPowerPlans
                    ? "Power plans: USB selective suspend set to Disabled (AC + DC) on all listed schemes."
                    : "Power plan: USB selective suspend set to Disabled (AC + DC) on the active scheme.");
        }
        else
        {
            Console.Error.WriteLine(
                "Could not update USB selective suspend via powercfg (GUID mismatch?). " +
                "Manually set: Power Options → USB settings → USB selective suspend → Disabled.");
        }

        if (pciAspmOff)
        {
            var aspmOk = schemes.Any(s => TrySetPciLinkStateOffForScheme(s, verbose));
            if (aspmOk)
            {
                Console.WriteLine("Power plan(s): PCI Express Link State Power Management → Off (AC + DC).");
            }
            else if (verbose)
            {
                Console.Error.WriteLine("powercfg could not set PCI Link State Power Management to Off.");
            }
        }

        _ = RunPowerCfg(verbose, "setactive", "SCHEME_CURRENT");
    }

    /// <summary>
    /// Resolves the active scheme GUID so we write the real plan when not using <c>SCHEME_CURRENT</c>
    /// (some builds behave more reliably with an explicit GUID when applying many plans).
    /// </summary>
    private static string GetActiveSchemeGuidOrPlaceholder()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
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

    private static bool TryDisableUsbSelectiveSuspendForScheme(string schemeGuid, bool verbose)
    {
        if (RunPowerCfg(verbose, "setacvalueindex", schemeGuid, SubgroupUsbSettings, UsbSelectiveSuspendSetting, ValueOff) != 0)
        {
            return false;
        }

        if (RunPowerCfg(verbose, "setdcvalueindex", schemeGuid, SubgroupUsbSettings, UsbSelectiveSuspendSetting, ValueOff) != 0)
        {
            return false;
        }

        if (verbose && !string.Equals(schemeGuid, "SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"  USB selective suspend disabled for scheme {schemeGuid}");
        }

        return true;
    }

    private static bool TrySetPciLinkStateOffForScheme(string schemeGuid, bool verbose)
    {
        if (RunPowerCfg(verbose, "setacvalueindex", schemeGuid, SubgroupPciExpress, PciLinkStateSetting, ValueOff) != 0)
        {
            return false;
        }

        if (RunPowerCfg(verbose, "setdcvalueindex", schemeGuid, SubgroupPciExpress, PciLinkStateSetting, ValueOff) != 0)
        {
            return false;
        }

        if (verbose && !string.Equals(schemeGuid, "SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"  PCI Link State → Off for scheme {schemeGuid}");
        }

        return true;
    }

    private static IEnumerable<string> EnumeratePowerSchemeGuids()
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("/list");

        using var p = Process.Start(psi);
        if (p is null)
        {
            yield break;
        }

        var stdout = p.StandardOutput.ReadToEnd();
        _ = p.StandardError.ReadToEnd();
        p.WaitForExit();

        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = PowerSchemeGuidLine.Match(line);
            if (m.Success)
            {
                yield return m.Groups[1].Value;
            }
        }
    }

    private static int RunPowerCfg(bool verbose, params string[] arguments)
    {
        try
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

            using var p = new Process { StartInfo = psi };
            p.Start();
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (verbose && (stdout.Length > 0 || stderr.Length > 0))
            {
                Console.WriteLine($"powercfg {string.Join(' ', arguments)} → {p.ExitCode}\n{stdout}{stderr}");
            }

            return p.ExitCode;
        }
        catch (Exception ex)
        {
            if (verbose)
            {
                Console.WriteLine($"powercfg failed: {ex.Message}");
            }

            return -1;
        }
    }
}
