using XboxHelper.Service.Focus;
using XboxHelper.Service.Options;

namespace XboxHelper.Service.Keyboard;

public interface ITouchKeyboardLauncher
{
    Task EnsureKeyboardVisibleAsync(
        TextInputFocusState focusState,
        KeyboardTriggerPolicy triggerPolicy,
        CancellationToken cancellationToken);
}
