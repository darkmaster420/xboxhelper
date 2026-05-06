using System.Diagnostics;
using System.Security.Principal;

namespace XboxHelper.Service.ServiceManagement;

public static class ServiceCli
{
    public const string ServiceName = "XboxHelperService";
    public const string DisplayName = "XboxHelper Service";

    public static async Task<int> HandleIfRequestedAsync(string[] args)
    {
        if (HasArg(args, "--install-service"))
        {
            return await InstallAsync(startAfterInstall: true);
        }

        if (HasArg(args, "--uninstall-service"))
        {
            return await UninstallAsync();
        }

        if (HasArg(args, "--start-service"))
        {
            return await StartAsync();
        }

        if (HasArg(args, "--stop-service"))
        {
            return await StopAsync();
        }

        return int.MinValue;
    }

    private static async Task<int> InstallAsync(bool startAfterInstall)
    {
        if (!IsAdministrator())
        {
            Console.Error.WriteLine("Installing service requires Administrator privileges.");
            return 1;
        }

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            Console.Error.WriteLine("Unable to determine executable path for service installation.");
            return 1;
        }

        var quotedExePath = $"\"{exePath}\"";
        var query = await RunScAsync($"query \"{ServiceName}\"");

        if (query.ExitCode == 1060)
        {
            var create = await RunScAsync(
                $"create \"{ServiceName}\" binPath= {quotedExePath} start= auto DisplayName= \"{DisplayName}\"");
            if (create.ExitCode != 0)
            {
                Console.Error.WriteLine(create.Output);
                return create.ExitCode;
            }
        }
        else if (query.ExitCode == 0)
        {
            var config = await RunScAsync($"config \"{ServiceName}\" binPath= {quotedExePath} start= auto");
            if (config.ExitCode != 0)
            {
                Console.Error.WriteLine(config.Output);
                return config.ExitCode;
            }
        }
        else
        {
            Console.Error.WriteLine(query.Output);
            return query.ExitCode;
        }

        var failure = await RunScAsync(
            $"failure \"{ServiceName}\" reset= 86400 actions= restart/5000/restart/10000/restart/30000");
        if (failure.ExitCode != 0)
        {
            Console.Error.WriteLine(failure.Output);
        }

        if (startAfterInstall)
        {
            var start = await RunScAsync($"start \"{ServiceName}\"");
            if (start.ExitCode != 0 && start.ExitCode != 1056)
            {
                Console.Error.WriteLine(start.Output);
                return start.ExitCode;
            }
        }

        Console.WriteLine($"Service '{ServiceName}' installed successfully.");
        return 0;
    }

    private static async Task<int> UninstallAsync()
    {
        if (!IsAdministrator())
        {
            Console.Error.WriteLine("Uninstalling service requires Administrator privileges.");
            return 1;
        }

        _ = await RunScAsync($"stop \"{ServiceName}\"");
        var delete = await RunScAsync($"delete \"{ServiceName}\"");
        if (delete.ExitCode != 0 && delete.ExitCode != 1060)
        {
            Console.Error.WriteLine(delete.Output);
            return delete.ExitCode;
        }

        Console.WriteLine($"Service '{ServiceName}' uninstalled.");
        return 0;
    }

    private static async Task<int> StartAsync()
    {
        if (!IsAdministrator())
        {
            Console.Error.WriteLine("Starting service requires Administrator privileges.");
            return 1;
        }

        var start = await RunScAsync($"start \"{ServiceName}\"");
        if (start.ExitCode != 0 && start.ExitCode != 1056)
        {
            Console.Error.WriteLine(start.Output);
            return start.ExitCode;
        }

        Console.WriteLine($"Service '{ServiceName}' started.");
        return 0;
    }

    private static async Task<int> StopAsync()
    {
        if (!IsAdministrator())
        {
            Console.Error.WriteLine("Stopping service requires Administrator privileges.");
            return 1;
        }

        var stop = await RunScAsync($"stop \"{ServiceName}\"");
        if (stop.ExitCode != 0 && stop.ExitCode != 1062)
        {
            Console.Error.WriteLine(stop.Output);
            return stop.ExitCode;
        }

        Console.WriteLine($"Service '{ServiceName}' stopped.");
        return 0;
    }

    private static bool HasArg(IEnumerable<string> args, string expected) =>
        args.Any(a => string.Equals(a, expected, StringComparison.OrdinalIgnoreCase));

    private static bool IsAdministrator()
    {
        var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static async Task<(int ExitCode, string Output)> RunScAsync(string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };

        process.Start();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, $"{stdout}{Environment.NewLine}{stderr}".Trim());
    }
}
