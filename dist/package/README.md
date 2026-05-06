# XboxHelper

Background Windows service skeleton for gamepad-first desktop text-input workflows.

## Run in console mode (development)

```powershell
dotnet run --project src/XboxHelper.Service
```

## Production packaging and install

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package-release.ps1
.\dist\package\XboxHelper.Service.exe --install-service
```

- Run installer in an elevated (Administrator) PowerShell window.
- Service points to the exact `XboxHelper.Service.exe` path you run the install command from.
- Re-running install updates the registered binary path and restarts cleanly.

## Uninstall service

```powershell
.\dist\package\XboxHelper.Service.exe --uninstall-service
```

## EXE Service Commands

- `--install-service` installs/updates and starts the Windows service.
- `--uninstall-service` stops and removes the Windows service.
- `--start-service` starts the service.
- `--stop-service` stops the service.

## Current Behavior

- Keyboard popup logic runs only when an Xbox controller is connected.
- Popup triggers on new editable-focus selection (for example clicking into a text field).
- Popup is debounced to avoid repeated launches on unchanged focus.

## Roadmap

- Improve desktop text-input detection with UI Automation (UIA) focus and pattern checks for more accurate browser/app coverage (including Firefox edge cases).
- Keep current Win32 class/process heuristics as fallback when UIA data is unavailable.
