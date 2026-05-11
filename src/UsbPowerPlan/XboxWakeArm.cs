using System.Diagnostics;

namespace UsbPowerPlan;

/// <summary>
/// Arms the Xbox Wireless Adapter for Windows to wake the PC using <c>powercfg /deviceenablewake</c>.
/// Device names must match strings returned by <c>powercfg /devicequery</c> (often from
/// <c>wake_programmable</c> or <c>wake_from_any</c>).
/// </summary>
internal static class XboxWakeArm
{
    /// <summary>Typical friendly name in Device Manager / powercfg output.</summary>
    private const string AdapterSubstring = "Xbox Wireless Adapter";

    /// <summary>Query flags tried in order; first hits used for stable naming.</summary>
    private static readonly string[] DeviceQueryFlags =
    [
        "wake_programmable",
        "wake_from_any",
    ];

    internal static int TryArmXboxWirelessAdapter(bool dryRun, bool verbose)
    {
        var names = DiscoverDisplayNames().Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0)
        {
            Console.WriteLine(
                "Wake: no “Xbox Wireless Adapter” device found in powercfg /devicequery lists. " +
                "Plug in the dongle and run elevated; check names with: powercfg /devicequery wake_from_any");
            return 0;
        }

        LogWakeArmedStatus("before");

        var anyOk = false;
        foreach (var name in names)
        {
            if (dryRun)
            {
                Console.WriteLine($"[dry-run] powercfg /deviceenablewake \"{name}\"");
                anyOk = true;
                continue;
            }

            var code = RunPowerCfg("deviceenablewake", name);
            if (code == 0)
            {
                Console.WriteLine($"Wake: armed \"{name}\" (powercfg /deviceenablewake).");
                anyOk = true;
            }
            else if (verbose)
            {
                Console.Error.WriteLine($"Wake: deviceenablewake failed ({code}) for \"{name}\".");
            }
        }

        if (!dryRun && !anyOk && names.Count > 0)
        {
            Console.Error.WriteLine(
                "Wake: powercfg /deviceenablewake failed for all matches. Run as Administrator " +
                "(and ensure the adapter appears under powercfg /devicequery wake_programmable).");
            return 2;
        }

        if (!dryRun && anyOk)
        {
            LogWakeArmedStatus("after");
            var armedAfter = GetWakeArmedAdapterLines().ToList();
            if (armedAfter.Count > 0)
            {
                Console.WriteLine("Wake: confirmed — Xbox wireless adapter appears in powercfg /devicequery wake_armed.");
            }
            else
            {
                Console.WriteLine(
                    "Wake: warning — enable completed but the adapter still does not appear in wake_armed. " +
                    "USB/firmware or driver policy may still block wake from this device.");
            }
        }
        else if (dryRun)
        {
            Console.WriteLine("[dry-run] After the above, check: powercfg /devicequery wake_armed");
        }

        return 0;
    }

    private static void LogWakeArmedStatus(string when)
    {
        var armed = GetWakeArmedAdapterLines().ToList();
        if (armed.Count > 0)
        {
            Console.WriteLine(
                $"Wake: {when} — adapter is already in the wake_armed list (PC can wake from this device):");
            foreach (var line in armed)
            {
                Console.WriteLine($"        {line}");
            }
        }
        else
        {
            Console.WriteLine(
                $"Wake: {when} — adapter is not in wake_armed (not configured to wake the PC yet; expected if wake was off).");
        }
    }

    private static IEnumerable<string> GetWakeArmedAdapterLines()
    {
        foreach (var line in DeviceQueryLines("wake_armed"))
        {
            if (IsXboxWirelessUsbAdapterLine(line))
            {
                yield return line.Trim();
            }
        }
    }

    private static IEnumerable<string> DiscoverDisplayNames()
    {
        foreach (var flag in DeviceQueryFlags)
        {
            foreach (var line in DeviceQueryLines(flag))
            {
                if (IsXboxWirelessUsbAdapterLine(line))
                {
                    yield return line.Trim();
                }
            }
        }
    }

    /// <summary>Match the USB dongle, not “Xbox Wireless Controller” (gamepad / BT).</summary>
    private static bool IsXboxWirelessUsbAdapterLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        if (line.Contains(AdapterSubstring, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return line.Contains("Xbox", StringComparison.OrdinalIgnoreCase) &&
               line.Contains("Wireless", StringComparison.OrdinalIgnoreCase) &&
               line.Contains("Adapter", StringComparison.OrdinalIgnoreCase) &&
               !line.Contains("Controller", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> DeviceQueryLines(string flag)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("/devicequery");
        psi.ArgumentList.Add(flag);

        using var p = Process.Start(psi);
        if (p is null)
        {
            yield break;
        }

        var stdout = p.StandardOutput.ReadToEnd();
        _ = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            yield break;
        }

        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = line.Trim();
            if (t.Length > 0)
            {
                yield return t;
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
