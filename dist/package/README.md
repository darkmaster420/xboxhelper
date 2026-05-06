# XboxHelper

Background Windows service skeleton for gamepad-first desktop text-input workflows.

## Run in console mode (development)

```powershell
dotnet run --project src/XboxHelper.Service
```

## Production packaging and install

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package-release.ps1
powershell -ExecutionPolicy Bypass -File .\dist\package\install-service.ps1
```

- Run installer in an elevated (Administrator) PowerShell window.
- Installed service files are placed in `C:\Program Files\XboxHelper\current`.
- Re-running install performs an in-place service update.

## Uninstall service

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\uninstall-service.ps1 -RemoveFiles
```

## Current Behavior

- Keyboard popup logic runs only when an Xbox controller is connected.
- Popup triggers on new editable-focus selection (for example clicking into a text field).
- Popup is debounced to avoid repeated launches on unchanged focus.

## Roadmap

- Improve desktop text-input detection with UI Automation (UIA) focus and pattern checks for more accurate browser/app coverage (including Firefox edge cases).
- Keep current Win32 class/process heuristics as fallback when UIA data is unavailable.
