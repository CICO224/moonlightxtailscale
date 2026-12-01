<img src="assets/icon.svg" width="64" height="64" alt="">

# MoonlightxTailscale

A small Windows 11 app that wakes your PC and starts a Moonlight stream with one click, over Tailscale.

- **Stream / Wake & stream**: if the PC is online, Moonlight starts streaming the default app. If it's offline, the app sends the wake command, waits for Sunshine to answer, then starts the stream.
- **Right-click a PC** (or `...`) for: stream another app, Wake PC, Test network, View details, Set up passwordless wake, Edit and Remove.
- **Connection**: shows whether Tailscale is connected (with a Connect button) and whether the wake relay phone is online.
- **Tray icon**: runs in the system tray, with an optional **Start with Windows** setting.

## Install / update

Needs the .NET 10 SDK to build (`dotnet-install.ps1 -Channel 10.0`), and the .NET 10 Desktop Runtime to run.

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

This installs to `%LOCALAPPDATA%\Programs\MoonlightTailscale` and adds Start Menu and Desktop shortcuts.

## Settings

PCs are managed in the app (**Add PC** / **Edit PC**). They're saved in `%APPDATA%\MoonlightTailscale\config.json`.

If the wake command is `ssh ...`, the app first runs it silently using key auth. If that fails, it opens a PowerShell window so you can type the password. Use **Set up passwordless wake** once to stop the password prompts.
