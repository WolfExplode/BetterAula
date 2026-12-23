# BetterAula

An unofficial Windows app for the **AULA HERO 84 HE** (wired, `372e:103e`), replacing AULA's web page. A sibling of BetterGhub: C#/WPF, one portable exe, nothing to install.

## Using it

1. Plug the keyboard in with its USB cable and close AULA's web page.
2. Run `BetterAula.exe`. It connects by itself.

Settings are stored in the keyboard, so the app doesn't have to stay open.

- **Actuation:** actuation point (0.10–3.40 mm), Rapid Trigger and dead zones, for all keys or only the selected ones.
- **Key map:** what each key sends on the Main, Fn and Fn1 layers, including media keys, mouse buttons and shortcuts.
- **Lighting:** effects, colour, brightness and speed for the keys and the side strip, plus per-key colours.
- **Profiles:** switch between the keyboard's three profiles; back up and restore a profile.
- **Settings:** Windows key lock, Mac mode, debounce, automatic calibration.

Select keys by clicking, Ctrl+clicking or dragging a box. Ctrl+A selects all, Ctrl+Z undoes and Ctrl+Y redoes.

## Safety

- The first change to a profile in each run saves a backup to `%APPDATA%\BetterAula\backups`.
- Each change is read back. If the keyboard kept something else, the app says so and shows the real value.
- There is no code here for firmware updates, factory reset, calibration or changing the polling rate. The polling rate is only shown, because writing it is unproven on this model.

## Not included

Macros, advanced keys (DKS, mod-tap, SOCD), switch calibration and music lighting. Existing ones stay in the keyboard untouched.

## Developing

Needs the .NET 8 SDK or later on Windows.

```powershell
.\build.ps1                                # dist\BetterAula.exe
dotnet run --project src\BetterAula -- --demo   # simulated keyboard
dotnet run --project tests\BetterAula.Tests     # tests, simulated keyboard
```

| Switch | What it does |
|---|---|
| `--demo` | Runs with a simulated keyboard; the real one is never opened. |
| `--probe <file>` | Read-only report of the connected keyboard. |
| `--snapshot <folder> [--small]` | Renders every page to PNG with a simulated keyboard. |

`dotnet run --project tests\BetterAula.Tests -- --hardware <backup.json>` makes one small change of each kind on the **real** keyboard, checks it, and puts the original back.

```
src/BetterAula/Core/       BoardState (all settings as one value, and the only write path), key layout, codes, effects
src/BetterAula/Device/     HID access, packet format, the real and simulated keyboards
src/BetterAula/Services/   KeyboardService: connection, edits, undo, backups
src/BetterAula/Views/      WPF pages
```

## Credits

The protocol was worked out by others. This app was written from the notes and tables in [hero68-config](https://github.com/MeWeGo/hero68-config) (MIT), [OpenAula](https://github.com/shizunavn/OpenAula) (Apache-2.0) and [HallJoy](https://github.com/PashOK7/HallJoy)'s HERO 84 firmware research. AULA is a trademark of its owner; this project is not affiliated with it.
