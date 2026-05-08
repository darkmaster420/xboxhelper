using System.Diagnostics;

namespace XboxDonglePower.Usb;

/// <summary>
/// Restarts the dongle’s PnP stack via <c>pnputil /restart-device</c>. After sleep, USB power can look fine
/// while the radio/controller session is stale; a restart often clears “connected but dead” behavior.
/// </summary>
public static class PnpUtilRestart
{
    /// <returns>0 success, 2 not elevated (when applying), 3 no matching devices, 1 pnputil failure.</returns>
    public static int RestartMatchedAdapters(
        IReadOnlyList<string> instanceIds,
        bool dryRun,
        bool verbose,
        Action<string>? logInfo = null,
        Action<string>? logError = null)
    {
        logInfo ??= Console.WriteLine;
        logError ??= s => Console.Error.WriteLine(s);

        if (instanceIds.Count == 0)
        {
            logError("No Xbox Wireless Adapter device instance was found (is the dongle plugged in?).");
            return 3;
        }

        if (!dryRun && !SetupDiPower.IsAdministrator())
        {
            logError("Restarting devices requires Administrator — use an elevated shell.");
            return 2;
        }

        var pnputil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        if (!File.Exists(pnputil))
        {
            logError($"pnputil.exe not found under {Environment.SystemDirectory}.");
            return 1;
        }

        var anyFailed = false;
        foreach (var id in instanceIds)
        {
            if (dryRun)
            {
                logInfo($"(dry-run) Would run: pnputil /restart-device \"{id}\"");
                continue;
            }

            logInfo($"Restarting PnP stack: {id}");
            var exit = RunPnputil(verbose, logInfo, logError, pnputil, "/restart-device", id);
            if (exit != 0)
            {
                logError($"pnputil exited with code {exit} for \"{id}\".");
                anyFailed = true;
            }
        }

        if (!dryRun && !anyFailed)
        {
            logInfo("Device restart finished. Re-pair or wake your controller if it does not reconnect.");
        }

        return anyFailed ? 1 : 0;
    }

    private static int RunPnputil(bool verbose, Action<string>? logInfo, Action<string>? logError, string pnputil, params string[] args)
    {
        try
        {
            logInfo ??= Console.WriteLine;
            logError ??= s => Console.Error.WriteLine(s);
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
                logInfo?.Invoke($"pnputil {string.Join(' ', args)} → {p.ExitCode}\n{stdout}{stderr}");
            }
            else if (!verbose && p.ExitCode != 0 && stderr.Length > 0)
            {
                logError?.Invoke(stderr.TrimEnd());
            }

            return p.ExitCode;
        }
        catch (Exception ex)
        {
            (logError ?? (s => Console.Error.WriteLine(s)))($"pnputil failed: {ex.Message}");
            return -1;
        }
    }
}
