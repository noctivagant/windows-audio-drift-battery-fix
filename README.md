# Audio drift on battery: test tool and fix

On some Windows laptops, sound and picture start in sync and the sound slowly runs
ahead while the laptop is on battery. It happens in every player and in video calls.
On the charger, everything stays in sync.

This repository has a tool that measures the problem (`diagnostics_tool`) and a script
that fixes it (`Fix-AudioDrift.ps1`).
Both were developed and tested on an **HP OmniBook Ultra Flip 14** (model 14-fh0xxx).

## Cause

On battery, Windows lets the SSD sleep deeper than on the charger. A playing video
keeps waking the drive, and each slow wake-up makes the audio system skip a few
milliseconds of sound. The skips add up, so the sound drifts ahead of the picture.

## Measure it

The tool plays silence on the default playback device and logs the gap between the
sound the audio system has taken and the sound it reports as played. A healthy system
keeps that gap constant. A growing gap is the drift.

1. Run `diagnostics_tool/HpDriverTest.exe`. It needs no .NET install. The file isn't
   code-signed, so Windows shows an "unknown publisher" warning the first time.

   To build the tool yourself instead, you need the .NET 10 SDK. The source is in
   `diagnostics_tool/src`:

   ```powershell
   dotnet run -c Release --project diagnostics_tool/src
   ```

2. Unplug the charger and start a video in any player. The fault needs a playing video
   to show up reliably.
3. Select a test time of 6 minutes or more and click **Start**.

The result is **Stable** if the gap changed by less than 20 ms, and **Drift detected**
otherwise. A healthy system changes by 0 to 1 ms.

## Fix it

Run the script in PowerShell as administrator:

```powershell
.\Fix-AudioDrift.ps1
```

The script gives five disk power settings the same value on battery as on the charger,
in every power plan:

| Setting | Setting ID | Battery, before | Battery, after |
|---|---|---|---|
| Hard disk burst ignore time | `80e3c60e-bb94-4ad8-bbe0-0d3195efc663` | 30 s | 0 s |
| Secondary NVMe Idle Timeout | `d3d55efd-c1ff-424e-9dc3-441be7833010` | 1000 ms | 2000 ms |
| Primary NVMe Idle Timeout | `d639518a-e56d-4345-8af2-b9f32fb26109` | 100 ms | 200 ms |
| NVMe NOPPME | `fc7372b6-ab2d-43ee-8797-15e9841f2cca` | Off (0) | On (1) |
| Primary NVMe Power State Transition Latency Tolerance | `fc95af4d-40e7-4b6d-835a-56d131dbc80e` | 50 ms | 15 ms |

The values are from an HP OmniBook Ultra Flip 14 (model 14-fh0xxx). The "after"
values are that laptop's charger values. Your laptop can have different values, and
the script copies whatever your charger values are.

The settings belong to the power plan, so the fix applies in every power mode. The
original battery values are saved to
`C:\ProgramData\AudioDriftFix\original-battery-values.csv`.

### Where to look

Windows hides these settings in the Settings app and in Control Panel. To see them
on your PC, list the disk group of the active power plan:

```powershell
powercfg /qh scheme_current 0012ee47-9041-4b5d-9b77-535fba8b1442
```

For each setting, the output ends with two lines:

- **Current AC Power Setting Index** is the charger value.
- **Current DC Power Setting Index** is the battery value.

The values are in hexadecimal, so `0x00000032` is 50. If the two lines differ for the
settings in the table, your laptop saves more disk power on battery, and the fix will
change them.

To undo the fix:

```powershell
.\Fix-AudioDrift.ps1 -Undo
```

The cost is that the SSD saves a little less power on battery.

## Results

Measured on an HP OmniBook Ultra Flip 14, model 14-fh0xxx (Intel Core Ultra 200V with
Intel Arc 140V graphics, Realtek audio with Intel Smart Sound Technology, BIOS W75
01.05.00, Windows 11 26H2), on battery with a video playing:

| Power mode | Without the fix | With the fix |
|---|---|---|
| Best power efficiency | +69 ms in 2.5 minutes | 0 ms in 6 minutes |
| Balanced | +110 ms in 2.5 minutes | 0 ms in 6 minutes |
| Best performance | +40 ms in 2 minutes (under bursts of processor load, no video) | 0 ms in 4 minutes |

The cause can differ on other laptops. Measure before and after you apply the fix.
Energy saver mode has not been tested.

## License

[MIT](LICENSE). The script changes Windows power settings. Use it at your own risk.
