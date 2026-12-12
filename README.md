<p align="center"><img src="docs/icon.png" width="112" alt="Moonlight x Tailscale icon"></p>

<h1 align="center">Moonlight x Tailscale</h1>

<p align="center">
  <b>Wake your gaming PC and start streaming it with one click, from anywhere.</b><br>
  A free, open-source Windows app for people who use <a href="https://moonlight-stream.org">Moonlight</a> and <a href="https://tailscale.com">Tailscale</a>.
</p>

<p align="center">
  <a href="https://github.com/CICO224/moonlightxtailscale/releases/latest"><b>⬇ Download</b></a>
  &nbsp;·&nbsp; <a href="docs/guide.md">Full guide</a>
  &nbsp;·&nbsp; <a href="docs/guide.md#troubleshooting">Help</a>
  &nbsp;·&nbsp; <a href="docs/CONTRIBUTING.md">Contribute</a>
</p>

<p align="center">
  <a href="https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml"><img src="https://github.com/CICO224/moonlightxtailscale/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/CICO224/moonlightxtailscale/releases/latest"><img src="https://img.shields.io/github/v/release/CICO224/moonlightxtailscale" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/CICO224/moonlightxtailscale" alt="MIT license"></a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/dashboard-dark.png">
  <img src="docs/images/dashboard-light.png" alt="The dashboard: Tailscale and the wake relay connected, HOME-PC streaming for 12 minutes, LIVING-ROOM offline">
</picture>

## What it does

Normally you'd turn the PC on (hard when you're not home), wait for it to boot, check Tailscale, open Moonlight, pick the PC and the app. **This app does all of that with one button.** Click **Wake & stream** and it:

1. **Turns Tailscale on** on your laptop if it's off.
2. **Wakes the PC**: directly when you're home, through a small always-on device (like an old Android phone) when you're away.
3. **Waits** until the PC is ready, then **starts Moonlight** with the right quality for where you are.

If the PC is already on, the button just says **Stream Desktop**.

## Features

- **One click** to wake and stream, or press **Ctrl+Alt+M** from anywhere.
- **Gets out of the way:** hides while Moonlight is open and comes back when you stop.
- **Your own quality presets:** set the resolution, frame rate, bitrate and codec for *Battery saver*, *Balanced* and *Max quality*, with a live preview and how much data an hour uses.
- **Quality that follows you:** home and away presets switch by themselves, *Battery saver* can kick in when you unplug, and the tray icon switches every PC at once.
- **Knows your connection:** *Home network · 4 ms*, *Relayed via SIN · 85 ms*, and a clear banner if Sunshine stops answering.
- **"PC is ready" notifications** with a **Stream now** button, and a tray icon that shows a green dot when a PC is ready.
- **Windows 11 look** in light and dark, a first-run **setup guide**, and **one-click updates** that are checked before installing.

<table>
  <tr>
    <td width="50%"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/sunshine-dark.png"><img src="docs/images/sunshine-light.png" alt="Banner explaining that Sunshine isn't answering, with steps and a Stream anyway button"></picture></td>
    <td width="50%"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/setup-dark.png"><img src="docs/images/setup-light.png" alt="Setup guide, step 3: choose your gaming PC from your Tailscale devices"></picture></td>
  </tr>
  <tr>
    <td align="center"><sub>Tells you what's wrong, and how to fix it</sub></td>
    <td align="center"><sub>Setup guide: pick your PC from your tailnet</sub></td>
  </tr>
  <tr>
    <td width="50%"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/preset-dark.png"><img src="docs/images/preset-light.png" alt="Editing the Balanced preset: 1080p, 60 fps, 25 Mbps, HEVC, with a live summary of 1920 × 1200 on this screen and about 11 GB of data per hour"></picture></td>
    <td width="50%"></td>
  </tr>
  <tr>
    <td align="center"><sub>Make each preset your own</sub></td>
    <td></td>
  </tr>
</table>

## What you need

| Device | Needs |
| --- | --- |
| **Gaming PC** (you stream *from* it) | [Sunshine](https://github.com/LizardByte/Sunshine), [Tailscale](https://tailscale.com/download), and [Wake-on-LAN](docs/guide.md#gaming-pc-wake-on-lan) turned on |
| **Laptop** (where this app goes) | Windows 11 or Windows 10 (2004+), [Moonlight](https://moonlight-stream.org) paired with the PC, Tailscale on the **same** account |
| **Relay** *(optional, to wake from away)* | Any always-on device on the PC's home network that can run SSH, e.g. an old Android phone with Termux ([how](docs/guide.md#relay-to-wake-from-away)) |

## Get started

1. Download **`MoonlightTailscale-x64.zip`** from the [latest release](https://github.com/CICO224/moonlightxtailscale/releases/latest) (`-arm64` only for ARM laptops like Snapdragon).
2. Right-click it › **Extract All…**, then double-click **`Install.cmd`**. If Windows says *"Windows protected your PC"*, click **More info › Run anyway** (the app isn't code-signed, that's all).
3. The **setup guide** opens: it finds Moonlight and Tailscale and lets you pick your gaming PC.
4. Click **Wake & stream**. 🎮

No admin rights needed, .NET is included, and updates install from inside the app. Stuck? See [Troubleshooting](docs/guide.md#troubleshooting), or press **Copy diagnostics** and include it in an [issue](https://github.com/CICO224/moonlightxtailscale/issues).

## Open source

This project is **open source** under the [MIT license](LICENSE): free to use, change and share. You're welcome to add to it:

- 🐛 **Found a bug or have an idea?** [Open an issue](https://github.com/CICO224/moonlightxtailscale/issues/new).
- 🛠️ **Want to build something?** Fork it, make your change and open a pull request. [CONTRIBUTING.md](docs/CONTRIBUTING.md) explains how to build, test and where everything lives.
- ⭐ **Like it?** A star helps other people find it.

Moonlight, Sunshine and Tailscale are separate projects under their own licenses; this app only launches them. Read how it keeps your devices safe in [Privacy and security](docs/guide.md#privacy-and-security).
