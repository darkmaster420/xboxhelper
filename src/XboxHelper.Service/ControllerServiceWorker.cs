using Microsoft.Extensions.Options;
using System.Runtime.InteropServices;
using XboxHelper.Service.Controller;
using XboxHelper.Service.Focus;
using XboxHelper.Service.Keyboard;
using XboxHelper.Service.Options;

namespace XboxHelper.Service;

public sealed class ControllerServiceWorker(
    ILogger<ControllerServiceWorker> logger,
    IOptionsMonitor<XboxHelperOptions> optionsMonitor,
    IXboxControllerMonitor controllerMonitor,
    ITextInputFocusMonitor focusMonitor,
    ITouchKeyboardLauncher keyboardLauncher) : BackgroundService
{
    private TextInputFocusState? _lastFocusState;
    private bool? _lastControllerConnected;
    private bool _lastEditableFocused;
    private string? _lastEditableSignature;
    private DateTimeOffset _lastKeyboardRequestAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("XboxHelper worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var options = optionsMonitor.CurrentValue;
            if (options.GamepadModeEnabled && options.DesktopInputFocus.Enabled)
            {
                var hasController = controllerMonitor.IsAnyControllerConnected();
                var focusState = await focusMonitor.GetCurrentAsync(stoppingToken);
                LogFocusDecision(focusState, options.DesktopInputFocus.VerboseFocusLogging, logger);
                LogControllerState(hasController, logger);

                if (!hasController)
                {
                    ResetEditableState();
                    var pollIntervalNoController = Math.Max(options.PollIntervalMs, 50);
                    await Task.Delay(pollIntervalNoController, stoppingToken);
                    continue;
                }

                var currentSignature = BuildEditableSignature(focusState);
                var isNewEditableSelection = focusState.IsEditableFieldFocused &&
                                             (!_lastEditableFocused ||
                                              !string.Equals(_lastEditableSignature, currentSignature, StringComparison.Ordinal));
                var shouldReopenHiddenKeyboard = focusState.IsEditableFieldFocused &&
                                                 !isNewEditableSelection &&
                                                 !IsTouchKeyboardVisible() &&
                                                 (DateTimeOffset.UtcNow - _lastKeyboardRequestAt) >= TimeSpan.FromMilliseconds(1200);

                if (isNewEditableSelection || shouldReopenHiddenKeyboard)
                {
                    await keyboardLauncher.EnsureKeyboardVisibleAsync(
                        focusState,
                        options.KeyboardTriggerPolicy,
                        stoppingToken);
                    _lastKeyboardRequestAt = DateTimeOffset.UtcNow;
                }

                _lastEditableFocused = focusState.IsEditableFieldFocused;
                _lastEditableSignature = focusState.IsEditableFieldFocused ? currentSignature : null;
            }

            var pollInterval = Math.Max(options.PollIntervalMs, 50);
            await Task.Delay(pollInterval, stoppingToken);
        }

        logger.LogInformation("XboxHelper worker stopping.");
    }

    private void LogFocusDecision(
        TextInputFocusState currentState,
        bool verboseFocusLogging,
        ILogger<ControllerServiceWorker> loggerInstance)
    {
        var changed = !Equals(_lastFocusState, currentState);
        if (!verboseFocusLogging && !changed)
        {
            return;
        }

        loggerInstance.LogInformation(
            "Focus decision: editable={IsEditable}, process={ProcessName}, element={ElementType}, changed={Changed}",
            currentState.IsEditableFieldFocused,
            currentState.ProcessName ?? "unknown",
            currentState.ElementType ?? "unknown",
            changed);

        _lastFocusState = currentState;
    }

    private void LogControllerState(bool connected, ILogger<ControllerServiceWorker> loggerInstance)
    {
        if (_lastControllerConnected.HasValue && _lastControllerConnected.Value == connected)
        {
            return;
        }

        loggerInstance.LogInformation("Controller state changed: connected={Connected}", connected);
        _lastControllerConnected = connected;
    }

    private static string BuildEditableSignature(TextInputFocusState focusState)
    {
        return $"{focusState.ProcessName ?? "unknown"}:{focusState.ElementType ?? "unknown"}";
    }

    private void ResetEditableState()
    {
        _lastEditableFocused = false;
        _lastEditableSignature = null;
    }

    private static bool IsTouchKeyboardVisible()
    {
        var handle = FindWindow("IPTip_Main_Window", null);
        return handle != IntPtr.Zero && IsWindowVisible(handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);
}
