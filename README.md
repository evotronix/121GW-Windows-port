# 121GW-Windows-port
eevblog 121GW port to windows made with Grok AI

Windows desktop port of the iOS 121GW companion (v1.4.22). Functions, BLE packet format, logging, continuity feedback, remote keys, and the Live / Sessions / Connect interface match the iOS app.

![windows_GW121_1](https://github.com/user-attachments/assets/bc8e6b86-a114-43d5-8493-4d6237c70318)
![windows_GW121_2](https://github.com/user-attachments/assets/fc0af116-662d-473d-bcf4-4783654b469c)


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

## Enable Bluetooth on the meter

Hold **1ms PEAK** until the BT icon appears, then Scan or leave Auto-reconnect on.
