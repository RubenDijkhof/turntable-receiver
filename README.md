# Turntable Receiver

Play a Bluetooth turntable through your Windows PC.

Some turntables can only stream to a Bluetooth speaker or headphones: they look for one by themselves and give you no way to pick a device. Windows can receive Bluetooth audio, but such a turntable doesn't recognise a PC as a speaker. This small app makes your PC look and behave like one.

It was made for the **Lenco LS-15** and its *VINYL STREAM* mode, and has only been tested with that turntable on one Windows 11 PC. Other turntables that work the same way may work too.

<p>
  <img src="docs/playing.png" width="300" alt="The main window with a spinning record, sound level and volume slider">
  <img src="docs/settings.png" width="300" alt="The settings panel">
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

1. Open the app, go to settings (the gear) and turn on **Show this PC as a speaker**. Windows asks for administrator rights.
2. **Restart the PC.**
3. Turn off other Bluetooth speakers and headphones nearby, so the turntable doesn't pick those.
4. In the app, click **Pair turntable**. If another device is already listed, use **Pair another device** in settings.
5. Switch the turntable to its streaming mode (*VINYL STREAM* on the LS-15) and accept the request in the app.
6. Play a record.

After that, open the app and switch the turntable to its streaming mode. Closing the window keeps the app running in the tray. To quit, right-click the tray icon and choose **Exit**.

## What it changes on your PC

**Show this PC as a speaker** changes the Bluetooth *Class of Device* for the whole PC, so **every** Bluetooth device sees it as a speaker. It sets two [values documented by Microsoft](https://learn.microsoft.com/en-us/windows-hardware/drivers/bluetooth/bluetooth-registry-entries), `COD Major` and `COD Type`, under `HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters`.

The app saves the original values first. To put them back, turn the switch off, or choose **Restore and exit** when you quit, and restart the PC. **Do this before you delete the app.**

The app also:

- turns on the Bluetooth audio service for the turntable you pair
- makes the PC visible to other Bluetooth devices while it is pairing, for up to 3 minutes
- adds itself to your startup apps if you turn on **Start with Windows**

It does not connect to the internet.

## Troubleshooting

| Problem | Try this |
|---|---|
| No pairing request | Check that you restarted the PC after step 1, and that other speakers and headphones are off. |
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
