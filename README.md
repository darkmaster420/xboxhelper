# Xbox Dongle power fix

Small **Administrator** utility to stop Windows from USB power-managing the **Xbox Wireless Adapter for Windows** (typical HWID includes `VID_045E`, `PID_02FE`, etc.).

It does two things — **both** matter for many “dongle dies after sleep” cases:

1. **Device registry** (`SetupDi` → device `Device Parameters`): sets these DWORDs to **0** on the matched adapter only:
   - `EnhancedPowerManagementEnabled`
   - `AllowIdleIrpInD3`
   - `SelectiveSuspendEnabled`

2. **Active power plan** (`powercfg`): sets **USB selective suspend** to **Disabled** on **AC and DC** for the **currently active** scheme.  
   On a typical PC this was still **Enabled** even after (1), which allows USB to idle during sleep.

Matching uses the **“Xbox Wireless Adapter for Windows”** name, `VID_045E` + `USB\` hardware IDs, known dongle PIDs, or “Xbox” + “Wireless” in the description. VID/PID are parsed from the HWID for logging.

## Requirements

- Windows 10/11, x64
- .NET 10 runtime (or publish self-contained — see below)
- **`--dry-run` / `--help`** work without elevation
- **Applying changes** requires **Run as administrator** (device registry + `powercfg`)

## Run from source

```powershell
dotnet run --project src/XboxDonglePower
```

## Build release (self-contained single file)

```powershell
dotnet publish src/XboxDonglePower -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -o dist
```

Then run `dist\XboxDonglePower.exe` as Administrator.

## Options

| Argument   | Meaning |
|-----------|---------|
| `--dry-run` | List matches only; no writes |
| `--verbose` | Log skipped devices / extra `powercfg` output (noisy) |
| `--skip-power-plan` | Only device registry; do not run `powercfg` |
| `--help` | Usage |

## After running

Unplug/replug the dongle or reboot once. If Windows Update changes the driver or you switch power plans, run again (device keys + plan USB setting).

**Modern Standby (S0 low power):** some PCs still limit USB in firmware/“network when asleep”; this tool covers OS-level USB/plan settings only.

## Verify USB selective suspend

```powershell
powercfg /query SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226
```

You want **Current AC** and **Current DC** index **0** (Disabled). GUIDs can differ slightly on older Windows; the tool tries a second fallback pair.

## Disclaimer

Edits `HKLM\SYSTEM\CurrentControlSet\Enum\...` for matching hardware and the active power scheme via `powercfg`. Use at your own risk; keep a restore point if you want an easy undo.
