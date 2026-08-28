# 121GW for Windows

Windows desktop port of the iOS 121GW companion (v1.4.22). Functions, BLE packet format, logging, continuity feedback, remote keys, and the Live / Sessions / Connect interface match the iOS app.

## Requirements

- Windows 10 2004 (build 19041) or later, or Windows 11
- Bluetooth LE radio
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Visual Studio 2022 (optional)

Bluetooth must be allowed for desktop apps. Pairing is not required; the meter advertises as `121GW` after a long-press of **1ms PEAK**.

## Build and run

```bat
dotnet build -c Release
dotnet run -c Release
```

The output executable is `bin\Release\net8.0-windows10.0.19041.0\121GW.exe`.

## What is identical

- Packet V2 decode (`0xF2` 19-byte frames, XOR checksum, ranges, dual display, SETUP pages)
- GATT characteristic `E7ADD780-B042-4876-AAE1-112855353CC1`
- Remote keys HOLD / MODE / REL▲ / RANGE / MIN-MAX / MEM / PEAK▼ / SETUP (short and long press; MODE long ≈ backlight)
- Auto-reconnect to the last meter
- LCD replica with BT/AUTO/1kHz/1ms/LowZ/BAT/APO, DC/AC/DC+AC, DIODE/CONT, REL/HOLD/MIN-MAX/MEM/dBm/TEST
- Header RSSI in dBm, meter battery voltage, meter clock
- Communication-lost and battery warnings (4.5 V / 4.2 V)
- Session logging with function-change pause, graph unit normalization, 25,000-point live trend window, full-resolution CSV
- Pinch/zoom equivalent: mouse wheel zoom, drag pan, double-click reset
- Internal temperature trace (toggle does not stop logging)
- Continuity beep with ON/OFF ohm hysteresis; diode conduction beep; thresholds synced from the meter beeper

## Windows-specific notes

- Vibration has no equivalent on a typical PC; the setting is stored but unused.
- Background BLE restore (`bluetooth-central`) is an iOS feature; on Windows the app must stay running.
- Sessions are stored in `%LOCALAPPDATA%\121GW\sessions.json`.
- Settings and last peripheral live under `HKCU\Software\121GW`.
- Export writes CSV/JPEG to the temp folder and opens them with the default app.

## Enable Bluetooth on the meter

Hold **1ms PEAK** until the BT icon appears, then Scan or leave Auto-reconnect on.
