<div align="center">

<img src="https://the-power-0.github.io/assets/8pm.svg" alt="8PM" width="110">

# 8PM PartyNite Extension

**One party. One controller session.**

QR Controller integration, game-specific layouts and background party sessions for Playnite.

[![Releases: Preview](https://img.shields.io/badge/Releases-Preview-DC1734?style=for-the-badge&logo=github&logoColor=white)](https://github.com/The-Power-0/8PM-PartyNite/releases)
[![Platform: Windows / Playnite 10](https://img.shields.io/badge/Platform-Windows%20%2F%20Playnite%2010-30303B?style=for-the-badge)](https://the-power-0.github.io/projects/8pm-partynite/)
[![Docs: Setup & Reference](https://img.shields.io/badge/Docs-Setup%20%26%20Reference-DC1734?style=for-the-badge)](https://the-power-0.github.io/projects/8pm-partynite/)

[Documentation](https://the-power-0.github.io/projects/8pm-partynite/) · [Releases](https://github.com/The-Power-0/8PM-PartyNite/releases) · [All projects](https://the-power-0.github.io/) · [Issues](https://github.com/The-Power-0/8PM-PartyNite/issues)

</div>

---

## Features

- **Persistent party session** — launches QR Controller independently of individual games, with an optional minimized start.
- **Game profiles** — searchable Playnite library, category filters, automatically discovered custom controller layouts and optional controller-count overrides.
- **Room and controller controls** — choose a startup room preference, use the live room toggle, and request native controller count changes.
- **Join QR display** — background import from the real QR Controller window without switching focus.
- **Fullscreen integration** — Start + Back/View opens PartyNite from focused Playnite; D-pad/stick, A/B and left/right navigate the panel. Mouse-clickable extension-owned top-right launcher in fullscreen; no Aniki ReMake theme edits required.
- **Playnite phone remote** — bundled 8PM Playnite layout for browsing with QR Controller phones, automatically restored between linked games without changing the controller count.
- **Saved links** — view, edit or remove existing game/profile and controller-count associations.
- **Window management** — automatically minimize QR Controller after native changes and background import (configurable).

- **Controller isolation** — reserve a single Xbox Series / Elite Series 2 controller for Playnite while the QR Controller DInput session is on. Independently checks game-facing enumeration before launch and restores owned HidHide rules on session end.

- **Integrated driver setup** — detects HidHide, downloads the architecture-specific official release and validates its Authenticode signature before launching setup.

## Get started

Install the .pext from [Releases](https://github.com/The-Power-0/8PM-PartyNite/releases), restart Playnite 10 and open Extensions → 8PM PartyNite. A separately installed, licensed QR Controller is required. The quick session toggle does not open the management panel on success. If reserving a physical Xbox, use **HidHide driver setup → Download & install HidHide** in the Session & QR page. PartyNite fetches and verifies the official installer; approve Windows administrator access, finish setup, reboot if requested, and close its Configuration Client. See [controller isolation setup](docs/controller-isolation.md).

For a phone-only session, disconnect the physical Xbox and, if needed, turn off host-controller isolation before enabling the phone session. Select **Use 8PM Playnite as menu layout** (automatically linked on first setup if no default exists), enable the session, and scan the join code. Use the phone stick and A/B in Playnite fullscreen. Ensure Playnite controller support is enabled; disable primary-controller-only if you want more than one connected phone to navigate. Native SDL DirectInput mapping depends on your QR Controller driver. If QR Controller was already open when the layout was installed, restart it when safe or import the standalone `controller.html` from the release. Linked game profiles and controller-count overrides remain unchanged; unlinked games keep the current layout.

Previously **PowerPad**: the extension GUID, DLL identity and settings are retained so existing mappings survive an in-place update. Open Room is an explicit preference; the live toggle also saves the startup preference. PartyNite reapplies the choice through the native room control after initialization and provides a live toggle, with readback verification. The preview uses native accessibility controls; live automation, background capture and window behavior depend on the installed QR Controller build.

## Documentation

| Where to go | What's there |
|---|---|
| [8PM PartyNite guide](https://the-power-0.github.io/projects/8pm-partynite/) | Setup, game profiles, session controls and troubleshooting |
| [Integrations & workflows](https://the-power-0.github.io/integrations/) | How the 8PM projects work together |
| [GitHub Releases](https://github.com/The-Power-0/8PM-PartyNite/releases) | Install packages and checksums |

## Credits

Independent of Playnite, QR Controller and Aniki ReMake. None of their software or assets are redistributed.

---

<div align="center">

**8PM PartyNite** · 8PM party gaming family

[All projects](https://the-power-0.github.io/) · [Source & issues](https://github.com/The-Power-0/8PM-PartyNite)

</div>

