using System.Diagnostics;

namespace XboxDonglePower.Usb;

/// <summary>
/// Restarts the dongle’s PnP stack via <c>pnputil /restart-device</c>. After sleep, USB power can look fine
/// while the radio/controller session is stale; a restart often clears “connected but dead” behavior.
/// </summary>
public static class PnpUtilRestart
{
    /// <returns>0 success, 2 not elevated (when applying), 3 no matching devices, 1 pnputil failure.</returns>
    public static int RestartMatchedAdapters(IReadOnlyList<string> instanceIds, bool dryRun, bool verbose)
    {
        if (instanceIds.Count == 0)
        {
            Console.Error.WriteLine("No Xbox Wireless Adapter device instance was found (is the dongle plugged in?).");
            return 3;
        }

        if (!dryRun && !SetupDiPower.IsAdministrator())
        {
            Console.Error.WriteLine("Restarting devices requires Administrator — use an elevated shell.");
            return 2;
        }

        var pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        if (!File.Exists(pnputil))
        {
            Console.Error.WriteLine($"pnputil.exe not found under {Environment.SystemDirectory}.");
            return 1;
        }

        var anyFailed = false;
        foreach (var id in instanceIds)
        {
            if (dryRun)
            {
                Console.WriteLine($"(dry-run) Would run: pnputil /restart-device \"{id}\"");
                continue;
            }

            Console.WriteLine($"Restarting PnP stack: {id}");
            var exit = RunPnputil(verbose, pnputil, "/restart-device", id);
            if (exit != 0)
            {
                Console.Error.WriteLine($"pnputil exited with code {exit} for \"{id}\".");
                anyFailed = true;
            }
        }

        if (!dryRun && !anyFailed)
        {
            Console.WriteLine("Device restart finished. Re-pair or wake your controller if it does not reconnect.");
        }

        return anyFailed ? 1 : 0;
    }

    private static int RunPnputil(bool verbose, string pnputil, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = pnputil,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            foreach (var a in args)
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
                Console.WriteLine($"pnputil {string.Join(' ', args)} → {p.ExitCode}\n{stdout}{stderr}");
            }
            else if (!verbose && p.ExitCode != 0 && stderr.Length > 0)
            {
                Console.Error.WriteLine(stderr.TrimEnd());
            }

            return p.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"pnputil failed: {ex.Message}");
            return -1;
        }
    }
}
