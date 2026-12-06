<p align="center"><img src="docs/icon.png" width="128" alt="Moonlight x Tailscale icon"></p>

<h1 align="center">Moonlight x Tailscale</h1>

<p align="center">
  <b>Wake your gaming PC and start streaming it with one click, from anywhere.</b><br>
  A small Windows app for people who use <a href="https://moonlight-stream.org">Moonlight</a> and <a href="https://tailscale.com">Tailscale</a>.
</p>

<p align="center">
  <a href="https://github.com/CICO224/moonlightxtailscale/releases/latest"><b>⬇ Download the latest version</b></a>
  &nbsp;·&nbsp; <a href="#download-and-install">Install guide</a>
  &nbsp;·&nbsp; <a href="#set-it-up-about-5-minutes">Setup</a>
  &nbsp;·&nbsp; <a href="#troubleshooting">Help</a>
</p>

<p align="center">
  <a href="https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml"><img src="https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/CICO224/moonlightxtailscale/releases/latest"><img src="https://img.shields.io/github/v/release/CICO224/moonlightxtailscale" alt="Latest release"></a>
</p>

![Moonlight x Tailscale](docs/screenshot.png)

---

## What it does

Streaming your gaming PC with Moonlight usually means: turn the PC on (hard if you're not home), wait for it to boot, check that Tailscale is connected, open Moonlight, pick the PC, pick the app. **This app turns all of that into one button.**

You click **Wake & stream**, and the app:

1. **Turns Tailscale on** on your laptop if it's off.
2. **Wakes the PC.** At home it sends the wake signal itself. Away from home it asks a small always-on device on your home network (for example an old Android phone) to do it.
3. **Waits** until the PC has booted and is ready to stream, and **tells you** with a notification.
4. **Starts Moonlight** with the right quality: sharp at home, lighter when you're away on a slower connection.

If the PC is already on, the button simply says **Stream Desktop** and starts right away.

### Is this for me?

Yes, if you already stream (or want to stream) a Windows gaming PC with **Moonlight + Sunshine** and use **Tailscale** so it works outside your home. It works with **your own** PC and **your own** Tailscale network; nothing is tied to anyone else's.

You don't need it if you only ever stream at home with the PC already on; Moonlight alone is fine for that.

---

## Features

| | |
| --- | --- |
| **One-click wake & stream** | Wakes the PC if needed, waits for it, then starts the stream. |
| **Gets out of the way while you play** | The window hides while Moonlight is open and comes back when you stop. The PC card shows *Streaming · N min* and a **Bring Moonlight to front** button. |
| **Stream shortcut** | Press **Ctrl+Alt+M** anywhere to wake and stream your PC. |
| **Status in the tray** | The tray icon gets a green dot when a PC is ready and a blue dot while you stream. |
| **Setup guide** | On first start it finds Moonlight and Tailscale and lets you pick your gaming PC from your tailnet. |
| **Wakes from anywhere** | At home it wakes the PC directly; away it goes through a relay device on your home network. |
| **Home and away quality** | Pick a quality for home and one for away (*Battery saver* 720p30, *Balanced* 1080p60 (both shaped to your screen, so a 16:10 laptop gets 1920×1200), *Max quality* = your screen, or Moonlight's own settings). The app notices where you are and switches by itself. |
| **Connection quality** | Each PC shows how it's connected and how fast, e.g. *Home network · 4 ms* or *Relayed via SIN · 85 ms · may stutter*. |
| **"PC is ready" notification** | Also when the PC was turned on some other way. Has a **Stream now** button. |
| **Moonlight settings, built in** | Change Moonlight's resolution, frame rate, bitrate, codec, audio and controller options without opening Moonlight. |
| **Finds the PC's network address for you** | The MAC address needed for waking is detected automatically at home. |
| **Connects Tailscale for you** | If Tailscale is off on your laptop, the app turns it on and carries on. |
| **Lives in the tray** | About 10–15 MB of memory there. Optional *Start with Windows*. Right-click the taskbar icon for *Wake & stream* shortcuts. |
| **One-click updates** | **Update to vX** downloads, checks and installs the new version, then reopens the app. |
| **Copy diagnostics** | One button copies a troubleshooting report to send to whoever is helping you (addresses partly hidden, no passwords or keys). |
| **Transparent taskbar** *(optional)* | Turns TranslucentTB on and off from the app. |

---

## What you need

You set this up once. If you already stream with Moonlight over Tailscale, you have most of it.

| Device | Needs |
| --- | --- |
| **Gaming PC** (the one you stream *from*) | [Sunshine](https://github.com/LizardByte/Sunshine), [Tailscale](https://tailscale.com/download), and **Wake-on-LAN** turned on ([how](#gaming-pc-wake-on-lan)) |
| **Laptop / PC** (the one you stream *to*, where this app goes) | Windows 11, or Windows 10 version 2004 or newer, [Moonlight](https://moonlight-stream.org) paired with the gaming PC, [Tailscale](https://tailscale.com/download) signed in to the **same** Tailscale account |
| **Relay** *(only to wake the PC when you're away from home)* | Any always-on device on the gaming PC's home network that can run SSH, e.g. an old Android phone with Termux ([how](#relay-to-wake-from-away)) |

Without a relay everything still works, but the app can only wake the PC when you're at home.

---

## Download and install

1. **Open the [latest release](https://github.com/CICO224/moonlightxtailscale/releases/latest)** and, under *Assets*, download:
   - **`MoonlightTailscale-x64.zip`** for almost all PCs (Intel or AMD).
   - **`MoonlightTailscale-arm64.zip`** only for ARM laptops (e.g. Snapdragon). Not sure? *Settings › System › About › System type* says "x64" or "ARM".
2. **Extract the zip.** Right-click it › *Extract All…*. Don't run it from inside the zip.
3. **Double-click `Install.cmd`.**
   - If Windows says *"Windows protected your PC"*, click **More info › Run anyway**. This appears because the app isn't code-signed (signing costs money), not because something is wrong.
4. The app opens. Continue with [Set it up](#set-it-up-about-5-minutes).

No admin rights are needed and nothing else has to be installed (.NET is included). The app goes to `%LOCALAPPDATA%\Programs\MoonlightTailscale`, with Start Menu and Desktop shortcuts.

<details>
<summary><b>Check the download (optional)</b></summary>

Each release has a `SHA256SUMS.txt`. In PowerShell, in the folder with the zip:

```powershell
Get-FileHash .\MoonlightTailscale-x64.zip -Algorithm SHA256
```

The result should match the line for that zip in `SHA256SUMS.txt`. The app's built-in updater does this check for you.
</details>

---

## Set it up (about 5 minutes)

The first time you open the app, a **setup guide** checks that Moonlight and Tailscale are ready and lists the PCs in your tailnet. Pick your gaming PC and it's added for you, then carry on from step 2. You can run the guide again any time from *Settings › Run setup guide*, or skip it and add the PC yourself:

1. **Add your PC.** Click **Add PC** and fill in:
   - **Name in Moonlight**: pick it from the list (these are the PCs you've paired in Moonlight).
   - **Tailscale address**: the PC's 100.x.y.z address, shown in the Tailscale app. (It's pre-filled with the address Moonlight uses; change it if that isn't the 100.x.y.z one.)
   - **Apps**: e.g. `Desktop, Steam Big Picture`. The first one is what the main button streams.
   - **Stream quality at home / away**: the defaults (*Max quality* at home, Moonlight's settings away) are a good start.
   - **MAC address**: with the PC on and your laptop on the same home network, press **Detect**. You can also leave it empty; the app fills it in by itself the first time it sees the PC at home.
   - **Wake it from away through a relay** *(optional)*: your relay's Tailscale address, SSH port (8022 for Termux) and user name.
2. **If you use a relay**: right-click the PC › **Set up passwordless wake…** and type the relay's password once. After that, waking from away needs no password. Do this once on each laptop.
3. **Try it**: turn the PC off (or let it sleep), click **Wake & stream**, and watch it come up.
4. *(Optional)* Under **Settings**, turn on **Start with Windows** so the app is always ready in the tray.

**While you play:** the window hides itself while Moonlight is open and comes back when you close Moonlight. Turn this off with *Settings › Hide while streaming*. Press **Ctrl+Alt+M** from anywhere to wake and stream your PC (*Settings › Stream shortcut*). The tray icon shows a **green dot** when a PC is ready and a **blue dot** while you're streaming.

Tip: right-click a PC for more: stream another app, wake without streaming, test the network, view details, edit or remove.

---

## How it works

```
 Your laptop ──Tailscale──▶ Relay (phone, always on, same home network as the PC)
     │                          │  "wake <PC's MAC>"
     │                          ▼
     └──────Tailscale──────▶ Gaming PC (Sunshine)  ◀── Moonlight streams from here
```

A PC that's switched off can only be woken by a "magic packet" sent **on its own home network**. Your laptop, away from home, can't send one there. So the app asks the relay, which *is* on that network, to send it (over SSH, through Tailscale). When you're **at home** the app notices and sends the packet itself.

The app then checks every few seconds whether the PC is on Tailscale and whether Sunshine (port 47989) answers. As soon as it does, it starts `Moonlight.exe stream "<PC>" "<App>"` with the quality options for where you are.

---

## Setting up each part

### Gaming PC: Wake-on-LAN

1. In the **BIOS/UEFI**, enable *Wake on LAN* (sometimes called *Power On By PCI-E*). Disable *ErP/EuP* if your board has it.
2. In Windows: *Device Manager › Network adapters › your adapter › Properties*:
   - *Power Management*: tick **Allow this device to wake the computer** and **Only allow a magic packet to wake the computer**.
   - *Advanced*: set **Wake on Magic Packet** to *Enabled*.
3. Wired (Ethernet) is the most reliable. Many Wi-Fi cards can't wake a PC that's fully off.

### Relay: to wake from away

Any always-on device on the PC's home network works. With an Android phone:

1. Install **Termux** (from F-Droid) and **Tailscale**, and sign in to Tailscale.
2. In Termux:
   ```sh
   pkg install openssh python
   pip install wakeonlan       # provides the "wakeonlan" command the app uses
   passwd                      # set a password (used once, for setup)
   sshd                        # starts the SSH server on port 8022
   whoami                      # your user name, e.g. u0_a123
   ```
3. Test it from your laptop: `ssh -p 8022 <user>@<relay-tailscale-ip> wakeonlan <MAC>`
4. Keep Termux running in the background, and turn off battery optimisation for Termux and Tailscale so Android doesn't stop them.

---

## Updating and uninstalling

- **Update**: when a new version is out, *Settings › Updates* shows **Update to vX**. One click downloads it, checks it, installs it and reopens the app. Your PCs and settings are kept. (Versions before v1.3: download the new zip and run `Install.cmd` again.)
- **Uninstall**:
  1. Turn off **Start with Windows** in the app, then right-click the tray icon › **Exit**.
  2. Delete `%LOCALAPPDATA%\Programs\MoonlightTailscale`, `%APPDATA%\MoonlightTailscale`, `%LOCALAPPDATA%\MoonlightTailscale` and the two shortcuts.
  3. *(Optional, v1.5+)* To remove its notification registration too, delete the `MoonlightTailscale.exe` entry under `HKEY_CURRENT_USER\Software\Classes\AppUserModelId` in Registry Editor.

Settings live in `%APPDATA%\MoonlightTailscale\config.json`. To set up another laptop with the same PCs, copy that file to the same place there before opening the app.

> **Upgrading from v1.0?** Your old wake command is converted into the new fields automatically (a backup is saved as `config.json.v1.bak`). Run *Set up passwordless wake* once more.

---

## Troubleshooting

**Getting help from someone?** Press **Copy diagnostics** (*Settings › Configuration and troubleshooting*) and paste the result to them. It shows versions, Tailscale and relay status, each PC's connection and recent activity, with addresses partly hidden and no passwords or keys.

| Problem | Fix |
| --- | --- |
| *"Windows protected your PC"* when installing | Click **More info › Run anyway** (the app isn't code-signed). |
| PC shows **Offline**, but it's on | Make sure Sunshine is running and the address is the PC's Tailscale IP. Right-click › *Test network*: port 47989 should be open. |
| **Awake · Sunshine isn't answering yet** (and a *Sunshine isn't answering* banner) | The PC is on but Sunshine isn't ready yet (or the PC's firewall blocks it). **Stream anyway** still opens Moonlight. If Moonlight can't connect, restart *Sunshine Service* on the PC and set it to start automatically. If you're away from home, you'll need a remote-desktop app on the PC (e.g. Chrome Remote Desktop or RustDesk) or someone at home to do it, so it's worth installing one beforehand. |
| The app disappeared when I opened Moonlight | That's *Hide while streaming*: it's in the tray and comes back when Moonlight closes. Turn it off in *Settings* if you'd rather keep the window open. |
| **Ctrl+Alt+M** does nothing | Another app is already using that shortcut (the app's status bar says so). Close that app or turn its shortcut off, then switch *Stream shortcut* off and on. |
| No notifications, or no **Stream now** button | Check *Windows Settings › System › Notifications*: notifications must be on for *Moonlight x Tailscale*, and *Do not disturb* off. |
| Wake does nothing | Check the relay shows **Online** in *Connection*, try the `ssh … wakeonlan` command by hand, and check the [Wake-on-LAN settings](#gaming-pc-wake-on-lan). |
| **Detect** can't find the MAC | The PC must be on and your laptop on the same home network (not a guest network or mobile hotspot). |
| Moonlight opens but can't find the host | The PC name must match Moonlight exactly, and this laptop must be paired with the PC in Moonlight. |
| Wake keeps asking for a password | Right-click the PC › *Set up passwordless wake…* on this laptop. |
| "The relay's identity changed" | You reinstalled Termux or replaced the relay. Delete `%LOCALAPPDATA%\MoonlightTailscale\known_hosts` and try again. |
| Stream stutters away from home | The PC card shows *Relayed* or high ms: lower *Stream quality away* (e.g. *Balanced* or *Battery saver*). |
| "Moonlight wasn't found" | *Settings › Moonlight › Browse…* and pick `Moonlight.exe`. |
| Old icon still showing after an update | Windows caches icons; it updates by itself, or after signing out and in. |

---

## Privacy and security

- **Nothing is sent anywhere** except to your own devices over Tailscale, plus a once-a-day check of this page's GitHub releases for updates (you can turn it off).
- **Updates are verified**: the app only downloads from this repository's releases and checks every download against the release's SHA-256 checksums before installing.
- **No commands from settings are ever run.** Wake settings are separate, strictly checked fields; the relay only ever receives `wakeonlan <MAC>`.
- **Locked-down SSH**: a dedicated key just for waking (never your personal key), your own SSH config ignored, no forwarding, and the relay's identity remembered. On the relay the key is limited to `restrict,command="wakeonlan <MAC>"`, so it can't open a shell.
- **Moonlight settings**: only the stream settings are read and written; Moonlight's pairing keys are never touched.
- Releases are built by GitHub Actions pinned to exact commits.

For a company deployment (central config, per-user access, audit log), see [MoonlightxTailscaleEnterprise](https://github.com/CICO224/moonlightxtailscaleenterprise).

---

## For developers

<details>
<summary><b>Build, test and release</b></summary>

Build from source (needs the .NET 10 SDK, no admin needed):

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
.\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet-sdk" -NoPath

dotnet test MoonlightTailscale.slnx                         # 126 unit tests
powershell -ExecutionPolicy Bypass -File .\install.ps1      # build and install on this PC (needs the .NET 10 Desktop Runtime)
powershell -File .\package.ps1                              # self-contained zip in artifacts\ (add -Arch arm64 for ARM)
powershell -File .\tools\make-icon.ps1                      # regenerate app.ico
```

Release: bump `<Version>` in `MoonlightTailscale.csproj`, then push a tag. GitHub Actions builds both zips, `SHA256SUMS.txt` and the release.

```powershell
git tag -a v1.5.1 -m "v1.5.1"
git push origin v1.5.1
```
</details>

<details>
<summary><b>Project layout</b></summary>

```
src/MoonlightTailscale/
  AppController.cs           status polling, wake, stream, notifications (keeps running in the tray)
  MainWindow*.cs / .xaml     dashboard, split into Hosts, Settings and Banners parts (created when opened, destroyed when closed)
  Controls.cs                Windows 11 style SettingRow and InfoBar controls
  SetupGuide.xaml(.cs)       first-run setup guide
  UiLogic.cs                 testable decisions behind the banners and setup guide
  StreamWatcher.cs           notices Moonlight starting and stopping (hide and reopen the window)
  GlobalHotkey.cs            Ctrl+Alt+M
  Notifications.cs           Windows notifications with a "Stream now" button
  HostDialog.xaml(.cs)       add / edit a PC
  MoonlightSettings*.cs      read and write Moonlight's own stream settings
  Services.cs                Tailscale, Moonlight, hardened SSH wake, local Wake-on-LAN, MAC detection, updates
  Diagnostics.cs             "Copy diagnostics" report with redaction
  Validation.cs              strict checks for everything that reaches a command line
  Config.cs                  settings file and migrations
tests/                       xUnit tests
.github/workflows/           CI on every push; release zips + checksums for v* tags
install.ps1 / package.ps1    build from source / build the release zip
setup.ps1                    installer (used by Install.cmd and the in-app updater)
tools/make-icon.ps1          draws app.ico
```
</details>

## License

[MIT](LICENSE). Moonlight, Sunshine and Tailscale are separate projects under their own licenses; this app only launches them.
