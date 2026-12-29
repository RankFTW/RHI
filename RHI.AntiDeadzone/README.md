# RHI Anti-Deadzone

This is RHI's adaptation of the native controller code from [RicardoMercy's Anti-Deadzone Manager](https://github.com/RicardoMercy/Anti-Deadzone-Manager/tree/63d838c0f521ebc969bd5a334877a308e80a41db/native). The [MIT licence](LICENSE) is included as resource 1 in every proxy.

Run `.\RHI.AntiDeadzone\build.ps1 -Test` from the repository root with Visual Studio C++ Build Tools and the Windows SDK installed. It builds and tests both architectures using the static CRT. RHI embeds the resulting DLLs. The smoke tests use a synthetic gamepad and check the Windows forwarding paths against the local OS. Test with a real controller in the target game to confirm the game uses the selected API.

| Build output under `bin/x64` or `bin/x86` | Game filename | Supported input |
| --- | --- | --- |
| `xinput.dll` | `xinput1_3.dll` or `xinput1_4.dll` | XInput state and extended state |
| `xinput9_1_0.dll` | `xinput9_1_0.dll` | Legacy XInput with different ordinal assignments |
| `version.dll` | `version.dll` | Windows.Gaming.Input.Gamepad in games that load the local version DLL |

RHI installs one proxy per game. It forwards to the corresponding system DLL and reads `RHI.AntiDeadzone.ini` alongside the proxy. It never loads a sibling backup. Neither the independent manager nor an overlay needs to run after configuring the profile. The worker and proxy stay loaded until the game exits. Close the game before removal.

- XInput and WGI share the same normalised calculation. Anti-deadzone and buffer are percentages from 0 to 100. When a stick has zero anti-deadzone that stick passes through unchanged, including its buffer. Circle uses radial distance. Cross and Square share the upstream per-axis calculation.
- A missing or disabled profile leaves inputs unchanged. The profile watcher reloads atomic replacements and handles deletion. Push profiles from RHI using an ASCII or UTF-8 file.
- The WGI path works on named thumbstick axes through the Gamepad interface. Arbitrary raw HID axes may belong to pedals, wheels or other controls, so the proxy leaves them alone. This build does not redirect Steam overlay detours or modify Xbox runtime imports.
- Avoid anti-cheat protected games.
