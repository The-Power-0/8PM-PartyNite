## 8PM PartyNite Extension 0.3.0 — Fullscreen Party Controls

- Open PartyNite from focused Playnite with **Start + Back/View** on an XInput controller. Navigate with the D-pad or left stick, A to select, B to close, and left/right to change dropdown choices. Ctrl+Shift+J and the existing menu/theme entry still work.
- A **Saved links** page shows all saved game-to-layout associations and optional count overrides; edit or remove existing mappings, including stale game IDs.
- Live room choices persist as the next-start preference. Room synchronization also runs after attaching to an already-running or restarted QR Controller.
- Expanded room control discovery supports named options, native toggle or invoke patterns, and a tightly bounded native-window pointer fallback for the compact open/secure switch. Setting readback is required to confirm changes; ambiguous or unverified actions are reported.
- QR Controller is minimized after native layout, count, room and background QR operations by default. This can be disabled separately from minimized startup.
- Existing extension ID, settings, profile mappings, and background QR workflow are retained.

Windows build and automated session, controller-input and room-geometry tests gate publication. Real-machine acceptance testing is still necessary for the exact QR Controller WebView build and controller drivers. XInput supports up to four menu-navigation slots; game controller assignment/count is unchanged.
