using Microsoft.Win32;

namespace XboxDonglePower.Usb;

/// <summary>
/// Sets <c>DisableSelectiveSuspend = 1</c> under USB-related service keys. This is a system-wide policy that
/// some PCs still respect when per-device <c>Device Parameters</c> and <c>powercfg</c> are not enough during sleep.
/// May require a reboot to fully take effect.
/// </summary>
public static class UsbGlobalServiceRegistry
{
    private static readonly string[] RelativeServicePaths =
    [
        @"SYSTEM\CurrentControlSet\Services\USB",
        @"SYSTEM\CurrentControlSet\Services\USBHUB3",
        @"SYSTEM\CurrentControlSet\Services\USBD",
    ];

    public static void Apply(bool dryRun, bool verbose)
    {
        foreach (var rel in RelativeServicePaths)
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(rel, writable: !dryRun);
                if (k is null)
                {
                    if (verbose)
                    {
                        Console.WriteLine($"USB global: key not found (skipped): HKLM\\{rel}");
                    }

                    continue;
                }

                if (dryRun)
                {
                    Console.WriteLine($"(dry-run) Would set HKLM\\{rel} → DisableSelectiveSuspend = 1 (DWORD)");
                    continue;
                }

                k.SetValue("DisableSelectiveSuspend", 1, RegistryValueKind.DWord);
                Console.WriteLine($"USB global: set HKLM\\{rel} DisableSelectiveSuspend = 1");
            }
            catch (UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"USB global: access denied (elevated admin required): HKLM\\{rel}");
            }
            catch (Exception ex)
            {
                if (verbose || !dryRun)
                {
                    Console.Error.WriteLine($"USB global: HKLM\\{rel}: {ex.Message}");
                }
            }
        }

        if (!dryRun)
        {
            Console.WriteLine("USB global: if sleep still cuts USB power, reboot once so the USB stack reloads these service keys.");
        }
    }
}
