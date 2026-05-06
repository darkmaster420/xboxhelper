namespace XboxHelper.Service.Focus;

public interface ITextInputFocusMonitor
{
    ValueTask<TextInputFocusState> GetCurrentAsync(CancellationToken cancellationToken);
}

public sealed record TextInputFocusState(bool IsEditableFieldFocused, string? ProcessName, string? ElementType);
