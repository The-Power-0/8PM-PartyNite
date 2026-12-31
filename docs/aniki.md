# Aniki ReMake integration

8PM PartyNite is a standalone Playnite 10 extension. It does not modify Aniki or Aniki Helper.

Access from Fullscreen without theme edits: press Start + Back/View on an XInput controller or Ctrl+Shift+J while Playnite is focused, or open `playnite://powerpad/` with a supported Windows URI launcher. This opens a panel; no URI can silently start a session.

Aniki theme authors can insert the standard Playnite SDK element into a suitable layout:

```xml
<ContentControl x:Name="PowerPad_SessionButton" />
```

Place it once in a controller-focusable region (such as a compatible quick-access view). It renders a normal WPF button that opens the same session panel. Use the theme's own focus/navigation handling and test with both keyboard and controller; no untested patch is applied automatically. A third-party theme update may replace local edits, so back up the theme and keep customizations separate. Documentation: https://api.playnite.link/docs/tutorials/themes/extensionIntegration.html

The extension exposes the integration surface, not a pre-patched Aniki binary. The quick session toggle is available from the Playnite Extensions menu. Live player roster support remains unverified.


Use the D-pad/left stick to move focus, A to select, B to close, and left/right to change choice fields. Menu navigation supports four XInput slots; it does not change game controller assignments. Text entry and native file pickers may still require a keyboard or mouse.
