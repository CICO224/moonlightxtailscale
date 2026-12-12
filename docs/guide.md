# Moonlight x Tailscale: full guide

[← Back to the README](../README.md)

- [Adding a PC by hand](#adding-a-pc-by-hand)
- [Gaming PC: Wake-on-LAN](#gaming-pc-wake-on-lan)
- [Relay: to wake from away](#relay-to-wake-from-away)
- [How it works](#how-it-works)
- [Updating and uninstalling](#updating-and-uninstalling)
- [Troubleshooting](#troubleshooting)
- [Privacy and security](#privacy-and-security)

---

## Adding a PC by hand

The setup guide adds your PC for you. To add one yourself (or another PC later), click **Add PC** and fill in:

- **Name in Moonlight**: pick it from the list (these are the PCs you've paired in Moonlight).
- **Tailscale address**: the PC's 100.x.y.z address, shown in the Tailscale app.
- **Apps**: e.g. `Desktop, Steam Big Picture`. The first one is what the main button streams.
- **Stream quality at home / away**: *Battery saver* (720p30), *Balanced* (1080p60), *Max quality* (your screen) or Moonlight's own settings. Presets are shaped to your screen, so a 16:10 laptop gets 1920×1200. The app notices where you are and switches by itself.
- **MAC address**: with the PC on and your laptop on the same home network, press **Detect**. You can also leave it empty; the app fills it in the first time it sees the PC at home.
- **Wake it from away through a relay** *(optional)*: your relay's Tailscale address, SSH port (8022 for Termux) and user name. Then right-click the PC › **Set up passwordless wake…** and type the relay's password once (once per laptop).

Right-click a PC for more: stream another app, wake without streaming, test the network, view details, edit or remove.

## Stream quality

Under **Stream quality** on the main window:

- **Battery saver / Balanced / Max quality preset › Edit**: choose the resolution (720p, 1080p, 1440p, 4K or this screen's), frame rate (up to what your screen shows), bitrate and, under *Advanced*, the video codec, HDR, V-Sync and frame pacing. The top of the window shows what the stream will be on this screen, and the slider shows about how much data an hour uses. **Reset to default** brings back the original values.
- **Use for every PC**: one preset for all your PCs until you change it back to *Each PC's own choice*. The same list is in the tray icon's menu under **Stream quality**.
- **Battery saver when unplugged**: streams use *Battery saver* while your laptop runs on battery.

Which one wins: *Use for every PC* first, then *Battery saver when unplugged*, then each PC's home / away choice. The PC card shows the one in use, e.g. *Battery saver (on battery)* or *Max quality (home)*.

## Gaming PC: Wake-on-LAN

1. In the **BIOS/UEFI**, enable *Wake on LAN* (sometimes called *Power On By PCI-E*). Disable *ErP/EuP* if your board has it.
2. In Windows: *Device Manager › Network adapters › your adapter › Properties*:
   - *Power Management*: tick **Allow this device to wake the computer** and **Only allow a magic packet to wake the computer**.
   - *Advanced*: set **Wake on Magic Packet** to *Enabled*.
3. Wired (Ethernet) is the most reliable. Many Wi-Fi cards can't wake a PC that's fully off.

Also worth doing while you're at the PC: open `services.msc`, set **Sunshine Service** to *Automatic*, and under *Recovery* choose *Restart the Service* for every failure. Installing a remote-desktop app (Chrome Remote Desktop or RustDesk) gives you a way back in if Sunshine ever stops while you're away.

## Relay: to wake from away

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

## How it works

```
 Your laptop ──Tailscale──▶ Relay (phone, always on, same home network as the PC)
     │                          │  "wake <PC's MAC>"
     │                          ▼
     └──────Tailscale──────▶ Gaming PC (Sunshine)  ◀── Moonlight streams from here
```

A PC that's switched off can only be woken by a "magic packet" sent **on its own home network**. Your laptop, away from home, can't send one there. So the app asks the relay, which *is* on that network, to send it (over SSH, through Tailscale). When you're **at home** the app notices and sends the packet itself.

The app then checks every few seconds whether the PC is on Tailscale and whether Sunshine (port 47989) answers. As soon as it does, it starts `Moonlight.exe stream "<PC>" "<App>"` with the quality options for where you are.

## Updating and uninstalling

- **Update**: when a new version is out, a banner and *Settings › Updates* offer **Update**. One click downloads it, checks it, installs it and reopens the app. Your PCs and settings are kept. (Versions before v1.3: download the new zip and run `Install.cmd` again.)
- **Uninstall**:
  1. Turn off **Start with Windows** in the app, then right-click the tray icon › **Exit**.
  2. Delete `%LOCALAPPDATA%\Programs\MoonlightTailscale`, `%APPDATA%\MoonlightTailscale`, `%LOCALAPPDATA%\MoonlightTailscale` and the two shortcuts.
  3. *(Optional, v1.5+)* To remove its notification registration too, delete the `MoonlightTailscale.exe` entry under `HKEY_CURRENT_USER\Software\Classes\AppUserModelId` in Registry Editor.

Settings live in `%APPDATA%\MoonlightTailscale\config.json`. To set up another laptop with the same PCs, copy that file to the same place there before opening the app.

**Checking a download by hand:** each release has a `SHA256SUMS.txt`. Run `Get-FileHash .\MoonlightTailscale-x64.zip -Algorithm SHA256` in PowerShell and compare. The built-in updater does this for you.

## Troubleshooting

**Getting help from someone?** Press **Copy diagnostics** (*Settings › Configuration and troubleshooting*) and paste the result to them. It shows versions, Tailscale and relay status, each PC's connection and recent activity, with addresses partly hidden and no passwords or keys.

| Problem | Fix |
| --- | --- |
| *"Windows protected your PC"* when installing | Click **More info › Run anyway** (the app isn't code-signed). |
| PC shows **Offline**, but it's on | Make sure Sunshine is running and the address is the PC's Tailscale IP. Right-click › *Test network*: port 47989 should be open. |
| **Sunshine isn't answering** banner | The PC is on but Sunshine isn't ready (or the PC's firewall blocks it). **Stream anyway** still opens Moonlight. If Moonlight can't connect, restart *Sunshine Service* on the PC and set it to start automatically. Away from home you'll need a remote-desktop app on the PC or someone at home. |
| The app disappeared when I opened Moonlight | That's *Hide while streaming*: it's in the tray and comes back when Moonlight closes. Turn it off in *Settings* to keep the window open. |
| **Ctrl+Alt+M** does nothing | Another app is already using that shortcut (the status bar says so). Free it, then switch *Stream shortcut* off and on. |
| No notifications, or no **Stream now** button | *Windows Settings › System › Notifications*: notifications on for *Moonlight x Tailscale*, *Do not disturb* off. |
| Wake does nothing | Check the relay shows **Online** under *Connection*, try the `ssh … wakeonlan` command by hand, and check [Wake-on-LAN](#gaming-pc-wake-on-lan). |
| **Detect** can't find the MAC | The PC must be on and your laptop on the same home network (not a guest network or mobile hotspot). |
| Moonlight opens but can't find the host | The PC name must match Moonlight exactly, and this laptop must be paired with the PC in Moonlight. |
| Wake keeps asking for a password | Right-click the PC › *Set up passwordless wake…* on this laptop. |
| "The relay's identity changed" | You reinstalled Termux or replaced the relay. Delete `%LOCALAPPDATA%\MoonlightTailscale\known_hosts` and try again. |
| Stream stutters away from home | The PC card shows *Relayed* or high ms: lower *Stream quality away* (e.g. *Balanced* or *Battery saver*). |
| "Moonlight wasn't found" | *Settings › Moonlight › Browse…* and pick `Moonlight.exe`. |
| Old icon still showing after an update | Windows caches icons; it updates by itself, or after signing out and in. |

## Privacy and security

- **Nothing is sent anywhere** except to your own devices over Tailscale, plus a once-a-day check of this project's GitHub releases for updates (you can turn it off).
- **Updates are verified**: the app only downloads from this repository's releases and checks every download against the release's SHA-256 checksums before installing.
- **No commands from settings are ever run.** Wake settings are separate, strictly checked fields; the relay only ever receives `wakeonlan <MAC>`.
- **Locked-down SSH**: a dedicated key just for waking (never your personal key), your own SSH config ignored, no forwarding, and the relay's identity remembered. On the relay the key is limited to `restrict,command="wakeonlan <MAC>"`, so it can't open a shell.
- **Moonlight settings**: only the stream settings are read and written; Moonlight's pairing keys are never touched.
- Releases are built by GitHub Actions pinned to exact commits.

For a company deployment (central config, per-user access, audit log), see [MoonlightxTailscaleEnterprise](https://github.com/CICO224/moonlightxtailscaleenterprise).
