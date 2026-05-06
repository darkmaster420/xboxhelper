namespace XboxHelper.Service.Options;

public sealed class XboxHelperOptions
{
    public const string SectionName = "XboxHelper";

    public int PollIntervalMs { get; set; } = 250;

    public bool GamepadModeEnabled { get; set; } = true;

    public KeyboardTriggerPolicy KeyboardTriggerPolicy { get; set; } = KeyboardTriggerPolicy.Hybrid;

    public DesktopInputFocusOptions DesktopInputFocus { get; set; } = new();
}

public sealed class DesktopInputFocusOptions
{
    public bool Enabled { get; set; } = true;

    public int KeyboardLaunchDebounceMs { get; set; } = 600;

    public bool VerboseFocusLogging { get; set; }
}

public enum KeyboardTriggerPolicy
{
    AutoOnFocus = 0,
    ConfirmOnly = 1,
    Hybrid = 2,
}
