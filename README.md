# Turntable Receiver

Play a Bluetooth turntable through your Windows PC.

Some turntables can only stream to a Bluetooth speaker or headphones: they look for one by themselves and give you no way to pick a device. Windows can receive Bluetooth audio, but such a turntable doesn't recognise a PC as a speaker. This small app makes your PC look and behave like one.

It was made for the **Lenco LS-15** and its *VINYL STREAM* mode, and has only been tested with that turntable on one Windows 11 PC. Other turntables that work the same way may work too.

<p>
  <img src="docs/playing.png" width="300" alt="The main window with a spinning record, sound level and volume slider">
  <img src="docs/settings.png" width="300" alt="The settings panel">
  <img src="docs/setup.png" width="300" alt="The main window warning that the PC is not ready to receive audio, with a Set up this PC button">
</p>

## Features

- Pairs with the turntable and connects again when it starts streaming
- Volume and mute for just the turntable, also in the Windows volume mixer under the app's own name and icon
- Alert when a record side seems to be finished
- Keeps playing from the system tray when you close the window
- Can start with Windows (off by default)

## Requirements

- Windows 11. Windows 10 version 2004 or later has the same Bluetooth audio feature, but is untested.
- A Bluetooth adapter that works with Windows

## Download

Get `TurntableReceiver.exe` from the [latest release](https://github.com/RubenDijkhof/turntable-receiver/releases/latest). There is no installer: put it in a folder of its own, where it may save its settings, so not in `Program Files`.

The app is not signed, so Windows may warn about an unknown publisher. If you would rather not run it, you can build it yourself.

## Build it yourself

You don't need to install anything, because the compiler comes with Windows. Download this repository and run this in its folder:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This creates `TurntableReceiver.exe` in the same folder.

## First use

1. Open the app. If it says **Not ready to receive audio**, click **Set up this PC** and confirm. Windows asks for administrator rights. This turns on *speaker mode*, [explained below](#speaker-mode-what-changes-on-your-pc).
2. **Restart the PC** when the app asks, and open the app again. Use *Restart*: with Fast Startup, *Shut down* doesn't fully restart Windows.
3. Turn off other Bluetooth speakers and headphones nearby, so the turntable doesn't pick those.
4. In the app, click **Pair turntable**. If another device is already listed, use **Pair another device** in settings.
5. Switch the turntable to its streaming mode (*VINYL STREAM* on the LS-15) and accept the request in the app.
6. Play a record.

After that, open the app and switch the turntable to its streaming mode. Closing the window keeps the app running in the tray. To quit, right-click the tray icon and choose **Exit**.

<a id="what-it-changes-on-your-pc"></a>

## Speaker mode: what changes on your PC

**This app changes a Bluetooth setting of Windows itself, and the change stays after you close the app.**

Every Bluetooth device announces what kind of device it is. A PC says "computer", and a turntable that only looks for speakers ignores it. Speaker mode makes your PC say "speaker" instead. No driver is installed or replaced.

| | Speaker mode off (Windows default) | Speaker mode on |
|---|---|---|
| Your PC shows up as | a computer | a speaker |
| The turntable | ignores the PC | can find it and connect |
| Who sees this | every Bluetooth device | every Bluetooth device |

Good to know:

- **It applies to the whole PC**, not just to this app or your turntable. Phones and other devices also see a speaker, and may show a speaker icon for your PC.
- **It only changes after you agree.** The app asks first, and Windows then asks for administrator rights.
- **It needs a restart**, both when you turn it on and when you turn it off.
- **The app checks the actual state** of your Bluetooth adapter. While the PC isn't ready, the main window says why and what to do.

### Turn it off again

Turn off **Show this PC as a speaker** in settings, or choose **Restore and exit** when you quit. Then restart the PC. This puts back the values the app saved before it changed anything.

**Do this before you delete the app.** Deleting it does not restore the setting.

### Technical details

Speaker mode sets the Bluetooth *Class of Device* with two [values documented by Microsoft](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-registry-entries): `COD Major` = 4 (audio) and `COD Type` = 5 (loudspeaker), under `HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters`. The original values, if there were any, are kept in `HKLM\SOFTWARE\TurntableReceiver` until you turn speaker mode off.

### Other changes

The app also:

- turns on the Bluetooth audio service for the turntable you pair
- makes the PC visible to other Bluetooth devices while it is pairing, for up to 3 minutes
- adds itself to your startup apps if you turn on **Start with Windows**

It does not connect to the internet.

## Troubleshooting

| Problem | Try this |
|---|---|
| "Not ready to receive audio" | Follow the step shown in the app. It tells you whether speaker mode is off, a restart is needed, Bluetooth is off, or the adapter didn't switch. |
| "The Bluetooth adapter didn't switch" | Your adapter or its driver may not support this change. Update the Bluetooth driver, or try another adapter. |
| No pairing request | Check that the app doesn't say **Not ready to receive audio**, and that other speakers and headphones are off. |
| Connected, but no sound | Switch the turntable out of its streaming mode and back. The LS-15 only sends sound when it makes the connection itself. |
| Sound stops after muting in the Windows volume mixer | Click the mute button in the app to unmute. Windows stops the stream while it is muted there, so the sound can take a few seconds to return. |
| Setup doesn't finish | Keep the turntable in its streaming mode and click **Finish setup**. |
| Alert comes too early | Lifting the needle, or a very quiet passage of about 25 seconds, looks the same as the end of a side. You can turn the alert off in settings. |

The **Activity** list in settings shows what happened. It can include Bluetooth addresses, so check it before sharing.

## How it works

| File | Purpose |
|---|---|
| `TurntableReceiver.cs` | Startup, Bluetooth device type and audio service |
| `MainWindow.cs`, `MainWindow.xaml` | The window, pairing and connection |
| `VolumeEntry.cs` | Finds and names the turntable in the Windows volume mixer, volume and mute |
| `SideEnd.cs` | Detects the end of a record side |
| `Tray.cs` | Tray icon and menu |

Windows receives and plays the audio through its [`AudioPlaybackConnection`](https://learn.microsoft.com/en-us/windows/apps/develop/media-playback/enable-remote-audio-playback) feature. The app waits for the turntable to connect, as a real speaker does.

## License

[MIT](LICENSE)

This project is not affiliated with or endorsed by Lenco.
