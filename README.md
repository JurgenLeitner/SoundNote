# Sound Note

A small Windows tray app that shows which sound device you're using.

- When the **sound output device** changes, a semi-transparent card appears in a corner of the screen for a moment, showing the new device.
- When the **microphone** changes, the same card shows the new microphone.
- Hold **Ctrl + Shift + Alt + D** to show both the speaker and the microphone. The card stays on screen while you hold the keys.
- Press **Ctrl + Shift + Alt + S** to switch to the next sound output device. The card shows which one you switched to.
- Press **Ctrl + Shift + Alt + M** to switch to the next microphone, the same way.
- Hover over the **tray icon** to see your current speaker and microphone. Click it (left or right) to open the menu, where you can switch devices or open the settings.

You can change the duration, opacity, corner and hotkey in the settings.

### SteelSeries Sonar
If you use SteelSeries Sonar, Windows only sees Sonar's virtual devices (for example "SteelSeries Sonar - Gaming"). Sound Note also shows **which real device Sonar is using**, in orange rows:

- **Sonar … plays on:** the physical output the Sonar channel is routed to. In Streamer mode this is the Monitoring device.
- **Sonar mic uses:** the physical microphone Sonar is using.

Changing a device inside the SteelSeries GG / Sonar app also shows the popup, usually within a second.

While Windows is using a Sonar device, the **switch hotkey (Ctrl + Shift + Alt + S)** changes the real device the Sonar channel plays on, so your sound keeps going through Sonar. Sonar's virtual devices are skipped. The same goes for the **mic switch hotkey (Ctrl + Shift + Alt + M)** while Windows is using the Sonar microphone: it changes the real microphone Sonar uses.

While Sonar is running, both switch hotkeys also **skip the devices you excluded in Sonar's own device lists**, for the channel being switched (for example, a speaker excluded for the Game channel, or a microphone excluded for the Sonar mic). Sound Note reads those lists from a temporary copy of Sonar's settings file, which it deletes right away. It never changes Sonar's settings.

The Sonar rows only appear while Sonar is running and Windows is using a Sonar device.

Sound Note gets this information from a local service built into SteelSeries GG, on your own computer. SteelSeries doesn't officially document that service, so a future GG update could break the Sonar rows. The rest of the app keeps working either way.

---

## Requirements
- Windows 10 or 11, 64-bit.
- Nothing else. The installer includes everything Sound Note needs.

## Installation

1. Download the latest **`SoundNote-Setup-x.y.z.exe`** from the **Releases** page.
2. Run it. If Windows SmartScreen says "Windows protected your PC", click **More info**, then **Run anyway**. Windows shows this for apps from small independent publishers.
3. Click through the wizard. You don't need administrator rights. Sound Note installs for your Windows account only, in `%LOCALAPPDATA%\Programs\Sound Note`, and adds a Start menu shortcut. A desktop shortcut is optional.
4. Leave **"Start Sound Note now"** ticked and click **Finish**.

**Tip:** Windows hides new tray icons in the **^** overflow area. To keep Sound Note visible, drag its blue speaker icon onto the taskbar. You can also turn it on under *Settings → Personalization → Taskbar → Other system tray icons*.

### Updating
Click the tray icon and choose **Check for updates…**, or download the newer `SoundNote-Setup-x.y.z.exe` from the Releases page and run it. The installer closes the running app and replaces it, and your settings are kept.

### Uninstalling
Go to *Settings → Apps → Installed apps → Sound Note → Uninstall*. The uninstaller closes the app, removes the autostart entry, and asks whether to delete your settings too.

---

## Usage

| What | How |
|---|---|
| See the current devices | Hover over the tray icon. |
| Show the devices on screen | Hold **Ctrl + Shift + Alt + D**. The card stays until you let go. |
| Switch to the next output device | Press **Ctrl + Shift + Alt + S**. Each press moves to the next device, in alphabetical order, and the card shows the new one. |
| Switch to the next microphone | Press **Ctrl + Shift + Alt + M**. Works the same way for microphones. |
| Switch the speaker or microphone | Click the tray icon, open **Sound output** or **Microphone**, and pick a device. |
| Open Windows sound settings | Click the tray icon and choose **Windows sound settings**. |
| Check for updates | Click the tray icon and choose **Check for updates…**. If there's a newer version, Sound Note can download the installer to your Downloads folder. It checks the installer's signature, then lets you install it now or later. |
| Change settings | Click the tray icon and choose **Settings…**. Starting Sound Note again from the Start menu also opens them. |
| Quit | Click the tray icon and choose **Exit**. |

Clicking the tray icon never shows the on-screen card. The card only appears when a device changes, or while you hold the hotkey.

**Windows' own shortcut still works.** Sound Note doesn't replace or block Windows' built-in device switcher. On Windows 11, press **Win + Ctrl + V** to open the quick sound output picker and switch devices as usual. Sound Note then shows the change.

### Settings
- **Show for:** how long the change popup stays on screen, from 0.2 to 30 seconds. The default is 1 second.
- **Background opacity:** how see-through the card is, from 20 to 100 %. The default is 80 %.
- **Position:** which corner of the main monitor the card appears in. The default is top right.
- **Show popup when the sound output device / microphone changes:** turn either one on or off.
- **Show devices hotkey:** click the box and press a new combination. It needs Ctrl and/or Alt plus a key; Shift is optional. **Default** puts back Ctrl + Shift + Alt + D.
- **Switch device hotkeys:** set the same way. **Default** puts back Ctrl + Shift + Alt + S for sound output and Ctrl + Shift + Alt + M for the microphone. Any hotkey can be turned off.

  All hotkeys must be different. If another app already uses a combination you pick, Sound Note warns you.
- **Start Sound Note with Windows:** on by default.
- **Preview:** shows the card with your unsaved settings.

Settings are saved in `%APPDATA%\SoundNote\settings.json`.

### Privacy
Sound Note doesn't collect, log or send any data. It never checks for updates on its own. Only when you click **Check for updates…** does it contact GitHub to look up the latest release, and it downloads only if you agree. Its only other network connection is to SteelSeries GG on your own computer, and only when GG is installed. When Sonar is installed, it also reads Sonar's excluded-device lists from a temporary copy of Sonar's local settings file. It doesn't accept connections from other computers. The hotkey feature only checks its own key combination; it doesn't record typing.

---

## Building from source

You need the **.NET 10 SDK** and **Inno Setup 6**:

```powershell
winget install Microsoft.DotNet.SDK.10 JRSoftware.InnoSetup
```

Then, in the project folder:

```powershell
.\build.ps1 -NoSign
```

This creates `publish\SoundNote.exe` (a portable app that runs without installing) and `dist\SoundNote-Setup-x.y.z.exe` (the installer). The version number is set in `installer\SoundNote.iss` and `src\SoundNote\SoundNote.csproj`.

### Project layout
```
src/SoundNote/
  AudioMonitor.cs   watches the default speaker and microphone (Windows Core Audio events) and switches devices
  CoreAudio.cs      Windows audio COM interfaces
  Sonar.cs          reads SteelSeries Sonar routing from GG's local service
  SonarExclusions.cs reads Sonar's excluded-device lists (read-only, from a temporary copy)
  Overlay.cs        the corner popup (timed and hold modes)
  Card.cs           draws the rounded, semi-transparent card
  Hotkey.cs         global hotkey with hold detection
  SettingsForm.cs   settings window
  Settings.cs       settings file and the Start with Windows entry
  TrayApp.cs        tray icon, menu and wiring
installer/SoundNote.iss   Inno Setup installer script
tools/                    build helper scripts (icon generation, optional code signing)
```

Contributions and bug reports are welcome. Please open an issue or a pull request.

---

## License

Copyright (C) 2026 Jurgen Leitner

Sound Note is free software. You can redistribute it and/or modify it under the terms of the **GNU General Public License v3.0**, as published by the Free Software Foundation. If you distribute a modified version, you must also make its source code available under the same license.

Sound Note is distributed **without any warranty**. See [LICENSE](LICENSE) for the full text.
