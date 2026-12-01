<img src="assets/icon.svg" width="64" height="64" alt="">

# MoonlightxTailscale

One-click "wake + stream" dashboard for Moonlight over Tailscale (Windows, no install needed).

- **Click a PC**: if it's online, Moonlight starts streaming the default app. If it's offline, the app sends the wake command, waits for Sunshine to answer, then starts the stream.
- **Right-click a PC**: PC status, Stream / Wake + Stream for each app, Wake PC, Test Network, Open Moonlight, View Details, Set up passwordless wake.
- **Header**: shows whether Tailscale is connected (click it to connect) and whether the wake relay phone is online.

## Run

```powershell
powershell -STA -ExecutionPolicy Bypass -File .\MoonlightTailscale.ps1
.\Install-Shortcut.ps1   # adds Desktop + Start Menu shortcuts
```

## Config (`config.json`)

| key | meaning |
| --- | --- |
| `name` | Host name exactly as shown in Moonlight |
| `address` | Tailscale IP of the PC (used for status checks) |
| `apps` / `defaultApp` | Moonlight app names |
| `wakeCommand` | Command that wakes the PC |

If the wake command is `ssh ...`, the app first runs it silently using key auth. If that fails, it opens a PowerShell window so you can type the password. Use **Set up passwordless wake** once to stop the password prompts.
