# Contributing

Thanks for helping out! Bug reports, ideas, docs fixes and code are all welcome.

## Reporting a bug or asking for a feature

[Open an issue](https://github.com/CICO224/moonlightxtailscale/issues/new). For bugs, paste the output of **Copy diagnostics** (*Settings › Configuration and troubleshooting*). It already hides addresses and contains no passwords or keys, but have a quick look before posting.

## Sending a change

1. Fork the repo and create a branch.
2. Make your change and add or update tests where it makes sense.
3. Run `dotnet test MoonlightTailscale.slnx`. It must pass with no warnings (warnings count as errors).
4. Open a pull request saying what changed and why. Screenshots help for UI changes.

Keep personal data out of code, tests and screenshots: no real IP addresses, MAC addresses, device or user names.

## Building

Needs the .NET 10 SDK on Windows (no admin needed):

```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
.\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet-sdk" -NoPath

dotnet test MoonlightTailscale.slnx                         # unit tests
powershell -ExecutionPolicy Bypass -File .\install.ps1      # build and install on this PC
powershell -File .\package.ps1                              # self-contained zip in artifacts\ (-Arch arm64 for ARM)
powershell -File .\tools\make-icon.ps1                      # regenerate app.ico
MoonlightTailscale.exe --demo-shots docs\images             # redraw the README pictures from made-up data
```

`--demo-shots` draws the windows off-screen with fake PCs and addresses, so the pictures never contain anything from your own setup.

## Project layout

```
src/MoonlightTailscale/
  AppController.cs           status polling, wake, stream, notifications (keeps running in the tray)
  MainWindow*.cs / .xaml     dashboard, split into Hosts, Settings and Banners parts
  Controls.cs                Windows 11 style SettingRow and InfoBar controls
  SetupGuide.xaml(.cs)       first-run setup guide
  UiLogic.cs                 testable decisions behind the banners and setup guide
  StreamWatcher.cs           notices Moonlight starting and stopping
  GlobalHotkey.cs            Ctrl+Alt+M
  Notifications.cs           Windows notifications with a "Stream now" button
  DemoShots.cs               README pictures (--demo-shots)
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

## Releasing (maintainers)

Bump `<Version>` in `src/MoonlightTailscale/MoonlightTailscale.csproj`, commit, then push a `vX.Y.Z` tag. GitHub Actions builds both zips, `SHA256SUMS.txt` and the release.
