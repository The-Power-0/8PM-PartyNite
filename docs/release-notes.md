## 8PM PartyNite Extension 0.4.1 — Integrated Driver Setup

- Added **HidHide driver setup** to Session & QR, including detection, **Download & install HidHide**, **Check driver**, progress/status, and the official release page.
- Retrieves the latest stable official HidHide GitHub release and selects a unique architecture-compatible installer. If no matching installer exists, PartyNite reports that rather than selecting the wrong architecture.
- Downloads only from GitHub's allowed HTTPS release hosts; checks the reported file size and SHA-256 when the release supplies one. Windows Authenticode trust and the exact Nefarius Software Solutions publisher must verify before the installer can run.
- Launches the official installer only after the user selects the install button. Windows administrator approval and any interactive installer/restart prompts remain in control of Windows/the official installer. No silent driver installation, no third-party executable mirrors, no forced reboot and no automatic replacement of an existing driver install.
- Detects installed CLI/driver response after setup, with clear messages for cancellation, missing or incompatible driver, signature failure, and restart requests.
- Installation is disabled while a game, party session, or pending isolation lease is active. Game launch is blocked while driver setup is in progress.
- Preserves all 0.4.0 controller isolation behavior and previous profile/settings data.

Windows build, setup policy tests, an unsigned-file signature-rejection test, independent input probe smoke test and release packaging gate publication. An actual signed installer download, UAC, driver install and possible reboot must be tested on a real Windows machine; CI does not install kernel drivers.
