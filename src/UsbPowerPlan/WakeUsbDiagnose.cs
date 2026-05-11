using System.Diagnostics;

namespace UsbPowerPlan;

/// <summary>Read-only snapshot of USB power + wake-related state (compare two PCs or before/after).</summary>
internal static class WakeUsbDiagnose
{
    private const string SubgroupUsb = "2a737441-1930-4402-8d77-b2bebba308a3";
    private const string SettingUsbSelectiveSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

    internal static void Run()
    {
        Console.WriteLine("=== UsbPowerPlan diagnose (no changes) ===");
        Console.WriteLine($"Time (local): {DateTime.Now:u}");
        Console.WriteLine($"Elevated: {Program.IsAdministrator()}");
        Console.WriteLine();

        Section("Active power scheme", RunPowerCfgOut("/getactivescheme"));
        Section(
            "USB selective suspend (plan value; 0 = Disabled)",
            RunPowerCfgOut("/query", "SCHEME_CURRENT", SubgroupUsb, SettingUsbSelectiveSuspend));

        Section("Devices currently wake-armed", RunPowerCfgOut("/devicequery", "wake_armed"));

        var prog = RunPowerCfgOut("/devicequery", "wake_programmable");
        Section(
            "Wake-programmable lines (filtered: Xbox / USB host / hub / xHCI)",
            FilterLines(prog, line =>
            {
                var l = line.ToUpperInvariant();
                return l.Contains("XBOX", StringComparison.Ordinal) ||
                       l.Contains("WIRELESS ADAPTER", StringComparison.Ordinal) ||
                       l.Contains("HOST CONTROLLER", StringComparison.Ordinal) ||
                       l.Contains("ROOT HUB", StringComparison.Ordinal) ||
                       l.Contains("XHCI", StringComparison.Ordinal) ||
                       l.Contains("EXTENSIBLE", StringComparison.Ordinal);
            }));

        Section("What last woke the system (if recorded)", RunPowerCfgOut("/lastwake"));
        Section("Available sleep states", RunPowerCfgOut("/a"));

        Console.WriteLine();
        Console.WriteLine(
            "Tip: save this output from the machine that fails and from the PC where wake works, then compare. " +
            "If the adapter never appears under wake_armed after deviceenablewake, the firmware or USB port " +
            "may not expose wake from that device.");
        Console.WriteLine();
        Console.WriteLine(
            "Outside Windows: BIOS/UEFI options such as wake from USB, deep sleep, ErP, and which USB ports stay " +
            "powered in S3 vary by laptop. Also try another physical USB port (often a rear port on desktops).");
    }

    private static void Section(string title, string body)
    {
        Console.WriteLine($"--- {title} ---");
        Console.WriteLine(string.IsNullOrWhiteSpace(body) ? "(no output)" : body.TrimEnd());
        Console.WriteLine();
    }

    private static string FilterLines(string input, Func<string, bool> keep)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var lines = input.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(keep)
            .ToArray();
        return lines.Length == 0 ? "(no matching lines)" : string.Join(Environment.NewLine, lines);
    }

    private static string RunPowerCfgOut(params string[] arguments)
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

            using var p = Process.Start(psi);
            if (p is null)
            {
                return "(could not start powercfg)";
            }

            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0 && stderr.Length > 0)
            {
                return stdout + Environment.NewLine + "[stderr] " + stderr.Trim();
            }

            return stdout;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
