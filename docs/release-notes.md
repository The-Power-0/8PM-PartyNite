First integration preview for Playnite 10. A Windows build and the session-state test harness must pass before release publication.

- Explicit session toggle: games never start or stop QR Controller.
- Optional remembered session mode, game/profile associations and default navigation layout.
- Steam library detection or manual QRController.exe selection.
- Experimental exact-match Windows accessibility profile selection and native QR capture; a pasted join URL works as a fallback.
- Playnite Desktop menu and game context menu, Ctrl+Shift+J in Playnite, playnite://powerpad/ URI, and a theme control for Aniki integration.

**This is a preview, not a validated QR Controller-specific integration.** Actual profile controls, native window capture and Aniki controller navigation require verification against your installed QR Controller and theme. No live player count or guaranteed player persistence. If QR Controller was started externally, PowerPad leaves it running when disabled; close it manually if desired. The plugin never changes drivers or game input settings.

Install the .pext using Playnite, restart, and open Extensions > PowerPad > Phone controllers in Desktop mode or Ctrl+Shift+J in Fullscreen. Configure the executable and accessible controls. See README for details.
