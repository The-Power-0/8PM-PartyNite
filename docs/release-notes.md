## 8PM PartyNite Extension 0.2.0 — Background Party Session

Formerly PowerPad. Upgrade in place: existing Playnite extension GUID and profile settings are preserved.

- Cross-architecture QR Controller process-image detection using limited-query handles, instead of 32-bit MainModule enumeration.
- Optional minimized startup and a separate session toggle that leaves the management panel closed.
- High-contrast dropdowns, category filters, game search and custom controller discovery from AppData.
- Native controller picker selection using the detected list and accessibility identifiers, with a manual fallback.
- Native +/- controller count controls (1–32) and optional per-game count preferences.
- Explicit Open Room / Room Security startup preference; guarded update of the existing config while QR Controller is stopped. Running rooms are not modified or restarted automatically.
- QR Controller background import remains best effort; Show & scan and manual link entry are available.
- Red 8PM branding and documentation.

This is a preview. Windows CI validates session logic and packaging; the actual UI Automation actions, room persistence, minimized startup and QR capture require local testing. A confirmed controller slot count is not a guarantee of individual game's controller support. No native tray integration is assumed.

Install the .pext, restart Playnite 10, and open **Extensions → 8PM PartyNite**.
