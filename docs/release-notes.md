## 8PM PartyNite Extension 0.4.0 — Controller Isolation

- **Playnite-only Xbox controller:** enabled by default for party sessions. Reserve the connected physical Xbox Series or Elite Series 2 controller for Playnite while using eight QR Controller DirectInput devices in games.
- Uses the official, separately installed HidHide driver. Detects supported physical Bluetooth/USB device instance paths and companion XInput paths, never a wildcard or virtual Xbox 360 controller.
- Independently checks game-facing XInput and DirectInput enumeration after applying rules and after each game's saved layout/count changes. A Playnite game launch is cancelled if a physical Xbox or any additional XInput device remains visible.
- Tracks reconnections during the session; a different supported host controller can be picked up when it reconnects. Turning PartyNite off restores only rules owned by PartyNite. A persistent restoration journal supports recovery after an interrupted session when Playnite restarts.
- The global HidHide allowlist cannot safely combine arbitrary external profiles with strict isolation. Existing unrelated application/device rules and inverse mode are not overwritten; PartyNite reports the conflict.
- If a new device stack is required, reconnect/power-cycle the controller and retry. If Playnite is already elevated, PartyNite can try restarting the identified Xbox device parent. It does not launch an unsolicited UAC prompt or restart the computer.
- All 0.3.0 features and saved profile/settings data remain intact. No driver is redistributed.

One-time setup: [install official HidHide](https://github.com/nefarius/HidHide/releases/latest), reboot if required, and close HidHide Configuration Client. Enable the phone session with only one supported physical Xbox connected. The session panel shows isolation state. If you use non-DInput phone layouts, turn off the reservation option before starting a party session.

Windows build, policy tests and an independent probe smoke test gate publication. Real Bluetooth/USB hardware, HidHide driver behavior, and individual games/emulators still require a live acceptance test. HidHide cannot block all Raw Input access, and a game already running when a new controller connects can retain old handles.
