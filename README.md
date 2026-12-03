# MoonlightxTailscale

[![CI](https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml/badge.svg)](https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/CICO224/moonlightxtailscale)](https://github.com/CICO224/moonlightxtailscale/releases/latest)

A small Windows app that wakes your gaming PC and starts a Moonlight stream with one click, from anywhere, over Tailscale.

![Moonlight x Tailscale](docs/screenshot.png)

- **Stream / Wake & stream**: if the PC is on, Moonlight starts streaming right away. If it's off, the app wakes it, waits for it to come up, then starts the stream.
- **Wakes the smart way**: at home it sends the Wake-on-LAN packet itself. When you're away it goes through a relay device (e.g. an old Android phone) on the PC's network.
- **Stream quality presets** per PC: *Battery saver* (720p30), *Balanced* (1080p60), *Max quality* (your screen's resolution and refresh rate), or Moonlight's own settings. Pick one **for home** and one **for away**: the app notices when you're on the PC's network and switches by itself.
- **Connection quality** on each PC: whether Tailscale reaches it over your home network, directly or through a relay, plus the latency (e.g. *Direct · 24 ms*), with a warning when the stream may stutter.
- **"PC is ready" notification** when a PC comes online, even if it was turned on some other way. Click it to open the app.
- **Moonlight settings in the app**: **Settings → Moonlight → Settings** changes Moonlight's own resolution, frame rate, bitrate, display mode, codec, audio and controller options without opening Moonlight. Only those values are touched; pairing keys are never read.
- **Taskbar shortcuts**: right-click the app's taskbar or Start icon → **Wake & stream &lt;PC&gt;**.
- **Right-click a PC** (or `···`) for: stream another app, Wake PC, Test network, View details, Set up passwordless wake, Edit and Remove.
- **Connection**: shows whether Tailscale is connected (with a Connect button) and whether the wake relay is online. If Tailscale is switched off on this device when you click *Wake & stream*, the app turns it on and carries on (if you're signed out, it opens Tailscale so you can sign in).
- **Tray app**: lives in the system tray (about 10 MB of memory there), with optional **Start with Windows** and a daily **update check**. **Update to vX** downloads the new version, checks it against the release's SHA-256 checksums, installs it and reopens the app.
- **Transparent taskbar** (optional): turns TranslucentTB on and off from the app.

---

## How it works

```
 This laptop ──Tailscale──▶ Relay (phone, always on, same home LAN as the PC)
     │                          │  ssh ... wakeonlan <MAC>
     │                          ▼
     └──────Tailscale──────▶ Gaming PC (Sunshine)  ◀── Moonlight streams from here
```

The laptop can't send a Wake-on-LAN packet to a PC that's switched off on a different network. So it SSHes into an always-on device on the PC's home network (the relay), and the relay sends the packet. When you're **at home**, the app notices (it remembers the PC's LAN address from Tailscale) and sends the packet directly, with no relay needed. Once the PC's Sunshine answers on Tailscale, the app runs `Moonlight.exe [preset options] stream "<PC>" "<App>"`.

---

## What each part needs (one-time)

### Gaming PC (the one you stream from)
1. **Sunshine** installed and running.
2. **Tailscale** installed and signed in to your tailnet.
3. **Wake-on-LAN** turned on: in the BIOS/UEFI, and in Windows under *Device Manager → network adapter → Properties → Power Management / Advanced* ("Wake on Magic Packet").
4. Note its **Tailscale IP** (100.x.y.z). You don't need its **MAC address** if you set it up at home: the app finds it for you (or see `ipconfig /all`, "Physical Address").

### Wake relay (e.g. an Android phone with Termux)
1. On the **same home network** as the gaming PC, and always on.
2. **Tailscale** installed and signed in.
3. An **SSH server** running (in Termux: `pkg install openssh`, then `sshd`; it listens on port **8022**).
4. A **`wakeonlan`** command that sends a magic packet to a MAC address.
5. Test it from any PC: `ssh -p 8022 <user>@<relay-tailscale-ip> wakeonlan <MAC>`

### Each laptop / PC you stream to
- Windows 10 or 11 (11 recommended for the full Windows 11 look)
- **Moonlight**, paired with the gaming PC (open Moonlight once and pair it)
- **Tailscale**, signed in to the **same** tailnet
- OpenSSH client (built into Windows 10/11; check with `ssh -V`)
- *(Optional)* **TranslucentTB** from the Microsoft Store, for the transparent taskbar switch

---

## Install

Anyone can use this with **their own** gaming PC, relay and Tailscale network. Nothing is tied to a particular tailnet.

### Option A: download from GitHub (easiest)
1. Go to the [**latest release**](https://github.com/CICO224/moonlightxtailscale/releases/latest) and download:
   - `MoonlightTailscale-x64.zip` for most PCs (Intel / AMD)
   - `MoonlightTailscale-arm64.zip` for Snapdragon / ARM laptops
2. Extract the zip and double-click **`Install.cmd`**.

It installs to `%LOCALAPPDATA%\Programs\MoonlightTailscale`, adds Start Menu and Desktop shortcuts, and opens the app. No admin rights are needed, and the app is self-contained, so **.NET doesn't need to be installed**.

> Windows SmartScreen may warn because the exe isn't signed: click **More info → Run anyway**.

### Option B: build from source
1. Install the .NET 10 SDK (no admin needed):
   ```powershell
   Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
   .\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet-sdk" -NoPath
   ```
2. Clone this repo, then run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```
   This build needs the **.NET 10 Desktop Runtime** on that PC (`winget install Microsoft.DotNet.DesktopRuntime.10`).

---

## First run on a new device

1. **Add your PC.** The app starts with an empty list. Click **Add PC** and fill in:
   - **Name in Moonlight**: pick from the list of PCs paired in Moonlight. It must match the name Moonlight shows exactly.
   - **Tailscale address**: the gaming PC's 100.x.y.z IP (or MagicDNS name).
   - **Apps**: e.g. `Desktop, Steam Big Picture`. The first one is what one click streams.
   - **Stream quality**: a preset, or *Default* to use Moonlight's own settings.
   - **MAC address**: the PC's network card, e.g. `AA-BB-CC-DD-EE-FF`. With the PC on and you on its home network, press **Detect**. If you leave it empty, the app fills it in by itself the first time it sees the PC online at home.
   - **Wake it from away through a relay** (optional): the relay's Tailscale IP, SSH port (8022 for Termux) and user.
2. **Set up passwordless wake**: right-click the PC → *Set up passwordless wake…* and enter the relay password once. **Do this on every device**, because each one has its own wake key. The key is pinned on the relay so it can only send the wake signal for that PC. Until you do this, waking from away opens an ssh window that asks for the password.

> **Upgrading from v1.0?** Your old wake command (`ssh -p … user@relay wakeonlan <MAC>`) is converted automatically into these fields on first start, and a backup is saved as `config.json.v1.bak`. Run *Set up passwordless wake* once more, because v1.1 uses its own dedicated key.
3. **Start with Windows**: turn it on under *Settings* if you want the app in the tray at sign-in.
4. **Transparent taskbar** (optional): install TranslucentTB, then flip the switch. To hide TranslucentTB's own tray icon, add `"hide_tray": true,` to
   `%LOCALAPPDATA%\Packages\28017CharlesMilette.TranslucentTB_v826wp6bftszj\RoamingState\settings.json`.

Settings are saved in `%APPDATA%\MoonlightTailscale\config.json`. To set up another device with the same PCs, copy that file to the same place on the new device before opening the app.

---

## Updating and uninstalling

- **Update**: from v1.3, press **Update to vX** in Settings › Updates. Otherwise download the latest release and run `Install.cmd` again (or `git pull` + `install.ps1`). Your settings are kept.
- **Uninstall**:
  1. Right-click the tray icon → **Exit**.
  2. Turn off *Start with Windows* first, or delete the `MoonlightTailscale` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
  3. Delete `%LOCALAPPDATA%\Programs\MoonlightTailscale`, `%APPDATA%\MoonlightTailscale` and the two shortcuts.

---

## Troubleshooting

Helping someone else? Ask them to press **Copy diagnostics** (Settings › Configuration and troubleshooting) and paste it to you. It lists versions, Tailscale and relay status, each PC's connection and recent activity. IP and MAC addresses are partly hidden, the tailnet and Windows user names are removed, and it never includes keys or passwords.

| Problem | Fix |
| --- | --- |
| PC shows **Offline**, but it's on | Make sure Sunshine is running and the address is the PC's Tailscale IP. Use *Test network*: port 47989 should be open. |
| **On Tailscale · Sunshine not responding** | The PC is awake but Sunshine isn't ready (or is blocked by the firewall). Wait or restart Sunshine. |
| Wake does nothing | Check the relay is **Online** in the Connection card, run the wake command by hand, and check Wake-on-LAN in the BIOS and adapter settings. |
| Moonlight opens but says the host isn't found | The PC name must match Moonlight exactly, and this device must be paired with the PC. |
| Wake keeps asking for a password | Run *Set up passwordless wake…* on this device. |
| "The relay's identity changed" | You reinstalled Termux or replaced the relay. Delete `%LOCALAPPDATA%\MoonlightTailscale\known_hosts` and try again. |
| Wake works away but not at home | Check *View details › Home network*: the app learns the PC's LAN address the first time Tailscale connects to it directly. |
| "Moonlight wasn't found" | *Settings → Moonlight → Browse…* and pick `Moonlight.exe`. |

---

## Security

- **No commands from settings are ever run.** Wake settings are separate fields (relay, port, user, MAC), each checked against a strict pattern, and passed to `ssh.exe` / `Moonlight.exe` as separate arguments. The relay only ever receives `wakeonlan <MAC>`.
- **Hardened ssh**: `-F none` (your own ssh config is ignored), a dedicated key (never your personal `id_ed25519`), batch mode, no forwarding, and the relay's identity remembered in the app's own `known_hosts`.
- **On the relay**, the key is added as `restrict,command="wakeonlan <MAC>"`, so it can't open a shell.
- **Local wake** is a plain UDP broadcast on your LAN. Nothing listens on the network, and the only outside request is the optional daily update check (GitHub's releases API).
- Releases are built by GitHub Actions pinned to exact commits and ship `SHA256SUMS.txt`, so you can check a download with `Get-FileHash`.

For a company deployment (central config, per-user access, audit log), see [MoonlightxTailscaleEnterprise](https://github.com/CICO224/moonlightxtailscaleenterprise).

---

## Building and testing

```powershell
dotnet test MoonlightTailscale.slnx      # 56 unit tests: migration, ssh args, presets, wake packet, home-network detection, updates
powershell -File .\package.ps1           # → artifacts\MoonlightTailscale-x64.zip + .sha256
powershell -File .\install.ps1           # build and install on this PC
```

---

## Publishing a new release (maintainer)

Push a version tag. GitHub Actions then builds both zips and attaches them to a new release:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

To build the zips locally instead, run `.\package.ps1` (add `-Arch arm64` for ARM). They're saved in `artifacts\`.

---

## Project layout

```
src/MoonlightTailscale/   C# / WPF app (.NET 10, Windows 11 Fluent theme)
  AppController.cs        status polling, wake, stream, settings (runs while in the tray)
  MainWindow.xaml(.cs)    main window (created when opened, destroyed when closed)
  Services.cs             Tailscale, Moonlight presets, hardened ssh wake, local Wake-on-LAN, updates
  Validation.cs           strict checks for everything that reaches a command line
  Config.cs               settings file + v1.0 migration (%APPDATA%\MoonlightTailscale\config.json)
tests/                    xUnit tests
.github/workflows/        CI on every push; release zips + checksums when a v* tag is pushed
install.ps1               build from source and install on this PC
package.ps1               build a portable, self-contained zip for other PCs
setup.ps1                 installer used by both (and by Install.cmd in the zip)
tools/make-icon.ps1       regenerates app.ico
```

## License

[MIT](LICENSE). Moonlight, Sunshine and Tailscale are separate projects under their own licenses; this app only launches them.
