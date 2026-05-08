using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using System.Text;

namespace XboxDonglePower.Service;

/// <summary>
/// Copies this build to Program Files and registers the Windows Service (prod “one exe” install).
/// </summary>
public static class ServiceSetup
{
    public const string ServiceName = "XboxDonglePower";

    private const string ProductDirName = "XboxDonglePower";

    private static readonly string InstallRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), ProductDirName);

    public static string InstalledExePath => Path.Combine(InstallRoot, "XboxDonglePower.exe");

    public static string InstalledAppSettingsPath => Path.Combine(InstallRoot, "appsettings.json");

    /// <summary>Embedded default config (single-file friendly).</summary>
    private const string EmbeddedAppsettingsResource = "XboxDonglePower.appsettings.json";

    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        if (id.IsSystem)
        {
            return true;
        }

        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <returns>0 ok, 2 not admin, 1 failure</returns>
    public static int Install()
    {
        if (!IsElevated())
        {
            Console.Error.WriteLine("Install requires Administrator (right-click → Run as administrator).");
            return 2;
        }

        var sourceExe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(sourceExe))
        {
            Console.Error.WriteLine("Could not resolve executable path.");
            return 1;
        }

        try
        {
            Directory.CreateDirectory(InstallRoot);
            var targetExe = InstalledExePath;

            if (!PathsEqual(sourceExe, targetExe))
            {
                Console.WriteLine($"Installing: {sourceExe}");
                Console.WriteLine($"         → {targetExe}");
                File.Copy(sourceExe, targetExe, overwrite: true);
            }
            else
            {
                Console.WriteLine($"Already running from install location: {targetExe}");
            }

            WriteDefaultAppSettingsIfMissing();
            EnsureEventLogSource();

            RemoveServiceIfPresent();

            if (!RunEncodedPowerShell(
                    $"New-Service -Name '{ServiceName}' -BinaryPathName '{BuildBinaryPathArgument()}' " +
                    $"-DisplayName 'Xbox Dongle Power Helper' -StartupType Automatic " +
                    $"-ErrorAction Stop",
                    out var err))
            {
                Console.Error.WriteLine(err);
                return 1;
            }

            RunScNoThrow("description", ServiceName, "Keeps the Xbox Wireless Adapter for Windows usable after sleep: USB power tweaks + adapter restart on resume. Edit appsettings.json in the install folder.");

            if (!RunEncodedPowerShell($"Start-Service -Name '{ServiceName}' -ErrorAction Stop", out err))
            {
                Console.Error.WriteLine(err);
                return 1;
            }

            Console.WriteLine("Install complete. Service is running. Logs: Event Viewer → Application → XboxDonglePower");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Install failed: {ex.Message}");
            return 1;
        }
    }

    /// <param name="purge">If true, delete Program Files folder after removing service.</param>
    public static int Uninstall(bool purge)
    {
        if (!IsElevated())
        {
            Console.Error.WriteLine("Uninstall requires Administrator.");
            return 2;
        }

        try
        {
            RemoveServiceIfPresent();

            if (purge && Directory.Exists(InstallRoot))
            {
                Console.WriteLine($"Removing {InstallRoot}...");
                Directory.Delete(InstallRoot, recursive: true);
            }
            else if (!purge && Directory.Exists(InstallRoot))
            {
                Console.WriteLine($"Left files in place: {InstallRoot} (use --uninstall-service --purge to delete).");
            }

            Console.WriteLine("Uninstall complete.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Uninstall failed: {ex.Message}");
            return 1;
        }
    }

    private static string BuildBinaryPathArgument()
    {
        var inner = "\"" + InstalledExePath + "\" --service";
        return inner.Replace("'", "''");
    }

    private static void WriteDefaultAppSettingsIfMissing()
    {
        if (File.Exists(InstalledAppSettingsPath))
        {
            Console.WriteLine("Keeping existing appsettings.json.");
            return;
        }

        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(EmbeddedAppsettingsResource);
        if (stream is null)
        {
            var names = string.Join(", ", asm.GetManifestResourceNames());
            Console.Error.WriteLine(
                $"Embedded '{EmbeddedAppsettingsResource}' not found. Resources: {names}");
            return;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        File.WriteAllText(InstalledAppSettingsPath, reader.ReadToEnd(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"Wrote default {InstalledAppSettingsPath}");
    }

    private static void EnsureEventLogSource()
    {
        if (OperatingSystem.IsWindows() && !EventLog.SourceExists("XboxDonglePower"))
        {
            EventLog.CreateEventSource("XboxDonglePower", "Application");
        }
    }

    private static void RemoveServiceIfPresent()
    {
        try
        {
            using var ctl = new System.ServiceProcess.ServiceController(ServiceName);
            if (ctl.Status != System.ServiceProcess.ServiceControllerStatus.Stopped)
            {
                ctl.Stop();
                ctl.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }
        catch (InvalidOperationException)
        {
            // not installed
        }

        RunScNoThrow("delete", ServiceName);
        Thread.Sleep(2000);
    }

    /// <summary>sc.exe delete may fail if missing; ignore.</summary>
    private static void RunScNoThrow(params string[] parts)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        foreach (var part in parts)
        {
            psi.ArgumentList.Add(part);
        }

        using var proc = Process.Start(psi);
        proc?.WaitForExit();
    }

    private static bool RunEncodedPowerShell(string script, out string errorText)
    {
        var bytes = Encoding.Unicode.GetBytes(script);
        var encoded = Convert.ToBase64String(bytes);

        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-EncodedCommand");
        psi.ArgumentList.Add(encoded);

        using var p = Process.Start(psi);
        if (p is null)
        {
            errorText = "Failed to start PowerShell.";
            return false;
        }

        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            errorText = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            return false;
        }

        errorText = string.Empty;
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            Console.WriteLine(stdout.TrimEnd());
        }

        return true;
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
