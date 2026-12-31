# BetterAula

An unofficial Windows app for the **AULA HERO 84 HE** (wired, `372e:103e`), replacing AULA's web page. A sibling of BetterGhub: C#/WPF, one portable exe, nothing to install.

## Using it

1. Plug the keyboard in with its USB cable and close AULA's web page.
2. Run `BetterAula.exe`. It connects by itself.

BetterAula keeps your profiles on the PC and writes the active one to the keyboard, which goes on using it without the app. Automatic profile switching and the gamepad only work while the app runs, so closing the window keeps it in the tray; right-click the tray icon to quit. **Settings** can turn that off, or start the app with Windows.

**Settings → Run as administrator** (off by default) restarts the app elevated, and Windows asks each time you open it. Together with *Start with Windows* it uses a scheduled task instead, so signing in shows no prompt.

- **Actuation:** actuation point (0.10–3.40 mm), Rapid Trigger and dead zones, for all keys or only the selected ones.
- **Key map:** what each key sends on the Main, Fn and Fn1 layers, including media keys, mouse buttons and shortcuts. Right-click one or more selected keys on Fn or Fn1 and choose **Clear** to remove their bindings, or **Reset to default** to bring the factory ones back. Keys can also open programs; see [Launching programs](#launching-programs).
- **Advanced keys:** snap tap (SOCD), mod-tap and toggle keys on the main layer, with one-click presets.
- **Gamepad:** a virtual Xbox 360 controller whose sticks and triggers follow how far down the keys are.
- **Lighting:** effects, colour, brightness and speed for the keys and the side strip, plus per-key colours. Brightness goes between the keyboard's whole steps by dimming the colour, for effects that use the colour you choose. The on-board profiles only store the dimmed colour.
- **Profiles:** as many as you like, one per application, with automatic switching, copying and linking. The keyboard's own memory can be used too.
- **Settings:** Windows key lock, Mac mode, debounce, automatic calibration.

While the app is in front, each key fills from the top as you press it, straight from its sensor with no smoothing. The fill is dim until Windows sees the key pressed, then bright.

- The fill is a share of the sensor's calibrated range, not millimetres, because the sensor doesn't respond evenly along the travel.
- Fn, media keys, shortcuts and some advanced keys fill but stay dim, because Windows doesn't report them as that key.
- A key without a saved calibration just lights up whole while pressed.

### Following Twinkle Tray's schedule

**Lighting → Follow Twinkle Tray's schedule** dims the keys and the side strip along with the time-of-day brightness set in Twinkle Tray.

- The brightness you choose on the Lighting page is what you get at 100%. With the schedule at 70, the keyboard gets 70% of it. Your profiles keep the brightness you chose.
- **Never dim below** sets the least light left at night. It also covers the times when Twinkle Tray's hardware brightness is 0 and only its software dimming goes further down. At 0% the lighting goes off.
- The schedule is read from `%APPDATA%\twinkle-tray\settings.json`, so changes you make there are followed within seconds. Twinkle Tray doesn't have to be running, but BetterAula does. Portable copies of Twinkle Tray keep that file elsewhere and aren't found.
- Fixed times, sun times, and the gradual (linear) and stepped modes work. Per-display brightness is ignored; the point's main value is used.
- Fades go in steps of 5% to limit how often the keyboard is written to. Effects that make their own colours only have the keyboard's whole steps.
- Pausing the schedule in Twinkle Tray brings back the full brightness. On-board memory isn't dimmed. After quitting BetterAula the keyboard stays at its last brightness.

### Launching programs

On the Key map page, select a key and use **Choose a program…** under *Launch application*. It takes programs, shortcuts, scripts and any other file.

- BetterAula has to be running, in the tray is enough. Turn on *Start with Windows* so it always is.
- The keyboard can't open programs itself. Each program gets a shortcut that the key sends: Ctrl+Shift+Alt with F1 to F12, then with 1 to 0. That makes 22 programs, shared by all profiles. Windows passes the shortcut to BetterAula, without a keyboard hook. Without BetterAula the key just sends the shortcut.
- Right-click a program in the list to remove it, once no key opens it.
- With *Run as administrator* on, programs are opened through Explorer so they don't run as administrator too.

### Profiles

The menu at the top right picks the profile in use. The first one, *Default*, starts as whatever the keyboard held when BetterAula first connected.

- **Add application** makes a profile for a program, starting with the settings in use. Choose its .exe, or use the picker button and click its window (Esc or right-click cancels).
- **Automatic switching** uses an application's profile while it has focus, and Default for everything else. Only the name of the program in front is looked at. A profile you pick by hand stays until you move to an application with another profile. Nothing switches while BetterAula itself is in front.
- **Copy settings from…** replaces a profile's settings with an independent copy.
- **Link to parent…** starts with the parent's settings and then follows its changes. Whatever you change in the linked profile stays its own.
- The switches on the Settings page belong to the whole keyboard, not to a profile.
- Windows running as administrator can't be clicked with the picker unless BetterAula runs as administrator too. Turn that on in Settings, or add them by their .exe.

**On-board memory.** The keyboard has three slots. BetterAula writes its active profile to one of them: the one that was active when it first connected. The other two are listed as on-board memory and only change when you select one and edit it. While one is in use, also after switching with Fn, automatic switching pauses.

Changing profile writes the settings that differ to the keyboard's memory. Profiles are stored in `%APPDATA%\BetterAula\profiles.json`. When the keyboard's slot and the active profile disagree, for example after using AULA's web page, the profile wins.

### Gamepad

Needs the free [ViGEmBus 1.22.0](https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0) driver. Its author has retired it, so it gets no more updates. The app doesn't install it.

- Each profile has its own assignments, response and on/off state, copied and linked like its other settings. The controller plugs in while a profile that has it on is in use, also after a restart. Undo doesn't cover gamepad settings.
- **On/off shortcut** works in every program and switches the profile in use. There is none until you choose one.
- While on, it keeps reading the assigned keys, and only those, when other programs are in front.
- The keys still type too, unless **Stop these keys from typing** is on. That uses a Windows keyboard hook, which some anti-cheat may object to and some games may see past. It can't tell keyboards apart, doesn't stop keys set to shortcuts or media, and only reaches programs running as administrator if BetterAula does too. Setting the keys to Nothing on the Key map page in that game's profile avoids all of this.
- Settings are stored with the profiles, not in the keyboard. An older `gamepad.json` is taken over into every profile.

Select keys by clicking, Ctrl+clicking or dragging a box. Ctrl+A selects all, Ctrl+Z undoes and Ctrl+Y redoes.

## Safety

- Each change is read back. If the keyboard kept something else, the app says so and shows the real value.
- There is no code here for firmware updates, factory reset, calibration or changing the polling rate. Key depth only reads the saved calibration and the sensors. The polling rate is only shown, because writing it is unproven on this model.

## Not included

Macros, dynamic keystroke (DKS), multi-point and release keys, switch calibration and music lighting. Existing ones stay in the keyboard untouched.

## Developing

Needs the .NET 8 SDK or later on Windows.

```powershell
.\tools\make-icon.ps1                      # redraws the app icon
.\build.ps1                                # dist\BetterAula.exe
dotnet run --project src\BetterAula -- --demo   # simulated keyboard
dotnet run --project tests\BetterAula.Tests     # tests, simulated keyboard
```

| Switch | What it does |
|---|---|
| `--demo` | Runs with a simulated keyboard; the real one is never opened. |
| `--minimized` | Starts in the tray. Used by *Start with Windows*. |
| `--probe <file>` | Read-only report of the connected keyboard. |
| `--snapshot <folder> [--small]` | Renders every page to PNG with a simulated keyboard. |

`dotnet run --project tests\BetterAula.Tests -- --hardware <backup.json>` makes one small change of each kind on the **real** keyboard, checks it, and puts the original back.

`build.ps1` works while the app is open. The new version waits beside it as `BetterAula.new.exe`, and the app shows an "Update ready, restart" button. Otherwise it goes in the next time the app starts.

```
src/BetterAula/Core/       BoardState (all settings as one value, and the only write path), key layout, codes, effects
src/BetterAula/Device/     HID access, packet format, the real and simulated keyboards
src/BetterAula/Services/   KeyboardService: connection, edits, undo; GamepadService: key depth to controller; ProfileStore; ProfileSwitcher; ScheduledBrightness
src/BetterAula/Input/      the window picker, the on/off shortcut, key blocking, and the hooks they use
src/BetterAula/Views/      WPF pages, tray icon
```

## Credits

The virtual controller uses [ViGEm.NET](https://github.com/nefarius/ViGEm.NET) (MIT).

The protocol was worked out by others. This app was written from the notes and tables in [hero68-config](https://github.com/MeWeGo/hero68-config) (MIT), [OpenAula](https://github.com/shizunavn/OpenAula) (Apache-2.0) and [HallJoy](https://github.com/PashOK7/HallJoy)'s HERO 84 firmware research. AULA is a trademark of its owner; this project is not affiliated with it.
