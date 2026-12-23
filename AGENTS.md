# Agent instructions

- After every code change, run the tests and then `.\build.ps1`; the user launches `dist\BetterAula.exe`. If the build fails because the exe is running, ask the user to close it.
- Every settings change goes through `BoardState.Write`, which writes only differences and reads them back. Don't write to the keyboard from anywhere else.
- Don't add firmware, factory reset, calibration or polling-rate writes without asking the user.
- Test with `--demo`, `--snapshot` or the test project. `--hardware` changes the real keyboard briefly: ask first.
