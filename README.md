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
- **CLI / `dotnet run`:** .NET 10 SDK/runtime on the build machine
- **Production single `.exe`:** no separate .NET install on the target PC (runtime bundled)
- **`--dry-run` / `--help`** work without elevation
- **Applying changes** requires **Run as administrator** (device registry + `powercfg`)

## Production (one self-contained `.exe`)

```powershell
.\scripts\package-release.ps1
```

Output: **`dist\release\win-x64\XboxDonglePower.exe`** (~50 MB). Defaults are embedded; the first install also writes **`%ProgramFiles%\XboxDonglePower\appsettings.json`** if missing (edit the `XboxDongle` section).

**Install (elevated):** `XboxDonglePower.exe --install-service` — copies to Program Files, registers service **XboxDonglePower**, starts it.

**Uninstall (elevated):** `XboxDonglePower.exe --uninstall-service --purge`

Logs: **Event Viewer** → Application → **XboxDonglePower**.

**Optional:** `.\scripts\install-service.ps1` / `uninstall-service.ps1` for scripted installs when `appsettings.json` sits beside the exe.

## Run from source

```powershell
dotnet run --project src/XboxDonglePower
```

## Manual `dotnet publish`

```powershell
dotnet publish src/XboxDonglePower -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist
```

## Desktop (e.g. AM5 + ASUS) vs laptop

The same **OS-level** fixes apply; **ERP / ErP** in BIOS mostly affects **power at wall plug (S5 / “off”)**, not necessarily **Sleep (S3)** USB behavior — so turning ERP on may not fix “dongle dies after sleep.”

**Worth trying if sleep still breaks USB:**

- Run this tool **elevated**, then **reboot** (machine-wide USB service keys need a restart).
- Leave **`PciAspmOff: true`** / **`--pci-aspm-off`** (default in `appsettings.json`) — relaxes **PCI Express link power** for the **xHCI** path on some AMD boards.
- Use **`--all-power-plans`** once if you use multiple power schemes.
- **Settings → System → Power → Additional power settings:** turn **Fast startup (recommended)** **Off** for testing (hybrid shutdown can confuse resume semantics).
- Install latest **AMD chipset** (and optional **USB** filter) from **AMD** or **ASUS** for your board (e.g. **Strix B650** class + **7800X3D**).
- Prefer a **rear USB-A port** from the **CPU or chipset** I/O, not a front-panel or HUB pass-through, when testing.

Per-device checks in Device Manager are still useful; this tool now also sets **`PnPCapabilities`** on **PCI USB xHCI** ancestors when it walks the parent chain from the dongle (host controller “turn off to save power”).

## Options

| Argument   | Meaning |
|-----------|---------|
| `--dry-run` | List matches only; no writes |
| `--verbose` | Log skipped devices / extra `powercfg` output (noisy) |
| `--skip-power-plan` | Only device registry; do not run `powercfg` |
| `--skip-ancestors` | Only tweak the adapter node (not USB parent chain) |
| `--all-power-plans` | Disable USB selective suspend (and optional PCI) on **every** plan |
| `--pci-aspm-off` | Set **PCI Express Link State** → Off (AC+DC); recommended on many AMD desktops |
| `--skip-global-usb` | Skip machine-wide `HKLM\…\Services\USB*` `DisableSelectiveSuspend` |
| `--restart-device` | After apply, run `pnputil /restart-device` on the dongle |
| `--restart-only` | Only restart the dongle (no registry / powercfg) |
| `--install-service` | (**elevated**) Copy to Program Files + register/start service |
| `--uninstall-service` | Remove service; add `--purge` to delete install folder |
| `--service` | Service mode (SCM); use `--install-service` for production |
| `--help` | Usage |

## After running

Unplug/replug the dongle or reboot once. If Windows Update changes the driver or you switch power plans, run again (device keys + plan USB setting).

**Modern Standby (S0 low power):** some PCs still limit USB in firmware/“network when asleep”; this tool covers OS-level USB/plan settings only.

## Verify USB selective suspend

```powershell
powercfg /query SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226
```

You want **Current AC** and **Current DC** index **0** (Disabled).

## Disclaimer

Edits `HKLM\SYSTEM\CurrentControlSet\Enum\...` for matching hardware and the active power scheme via `powercfg`. Use at your own risk; keep a restore point if you want an easy undo.
