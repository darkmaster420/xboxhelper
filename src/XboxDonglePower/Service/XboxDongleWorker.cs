using System.Windows.Forms;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using XboxDonglePower.Options;
using XboxDonglePower.Usb;

namespace XboxDonglePower.Service;

public sealed class XboxDongleWorker : BackgroundService
{
    private readonly ILogger<XboxDongleWorker> _logger;
    private readonly IOptionsMonitor<XboxDongleOptions> _options;
    private Thread? _pumpThread;
    private PowerResumeMessageForm? _form;
    private readonly object _debounceGate = new();
    private CancellationTokenSource? _resumeDebounceCts;

    public XboxDongleWorker(ILogger<XboxDongleWorker> logger, IOptionsMonitor<XboxDongleOptions> options)
    {
        _logger = logger;
        _options = options;
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var o = _options.CurrentValue;
        if (o.ApplyOnServiceStart)
        {
            _logger.LogInformation("Running registry + power-plan apply on service start...");
            var code = SetupDiPower.ApplyDisableEnhancedPowerManagement(
                dryRun: false,
                verbose: o.VerboseApply,
                skipPowerPlan: o.SkipPowerPlan,
                skipAncestors: o.SkipAncestors,
                allPowerPlans: o.AllPowerPlans,
                pciAspmOff: o.PciAspmOff,
                skipGlobalUsbRegistry: o.SkipGlobalUsbRegistry);

            if (code != 0)
            {
                _logger.LogWarning("Apply finished with exit code {Code}", code);
            }
            else
            {
                _logger.LogInformation("Apply finished successfully.");
            }
        }

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = _options.CurrentValue;
        if (o.RestartOnResume)
        {
            _logger.LogInformation("Power resume handling enabled (debounce {Ms} ms).", o.ResumeDebounceMilliseconds);
            _pumpThread = new Thread(RunMessagePump)
            {
                Name = "XboxDonglePower-PowerPump",
                IsBackground = true,
            };
            _pumpThread.SetApartmentState(ApartmentState.STA);
            _pumpThread.Start();
        }
        else
        {
            _logger.LogInformation("Restart-on-resume is disabled in appsettings.");
        }

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
    }

    private void RunMessagePump()
    {
        ApplicationConfiguration.Initialize();
        _form = new PowerResumeMessageForm(OnSystemResume);
        Application.Run(_form);
    }

    private void OnSystemResume()
    {
        var o = _options.CurrentValue;
        var ms = Math.Clamp(o.ResumeDebounceMilliseconds, 500, 120_000);
        lock (_debounceGate)
        {
            _resumeDebounceCts?.Cancel();
            _resumeDebounceCts?.Dispose();
            _resumeDebounceCts = new CancellationTokenSource();
            var token = _resumeDebounceCts.Token;
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        await Task.Delay(ms, token).ConfigureAwait(false);
                        _logger.LogInformation("Resume debounce elapsed; restarting Xbox Wireless Adapter via pnputil...");
                        var ids = SetupDiPower.EnumerateMatchedXboxWirelessInstanceIds(o.VerboseApply);
                        PnpUtilRestart.RestartMatchedAdapters(
                            ids,
                            dryRun: false,
                            verbose: o.VerboseApply,
                            logInfo: m => _logger.LogInformation("{Message}", m),
                            logError: m => _logger.LogError("{Message}", m));
                    }
                    catch (OperationCanceledException)
                    {
                        // superseded by another resume
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to restart adapter after resume.");
                    }
                },
                token);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_debounceGate)
        {
            _resumeDebounceCts?.Cancel();
            _resumeDebounceCts?.Dispose();
            _resumeDebounceCts = null;
        }

        if (_form is { IsDisposed: false })
        {
            try
            {
                _form.Invoke(CloseForm);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not close power message form cleanly.");
            }
        }

        _pumpThread?.Join(TimeSpan.FromSeconds(10));
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private void CloseForm()
    {
        _form?.Close();
    }
}
