## 8PM PartyNite Extension 0.5.0 — Phone Remote & Fullscreen Launcher

- Bundled original **8PM Playnite** Flex phone controller layout: large browse stick, A select/B back, shoulder and menu controls; compatible with QR Controller's native custom layout system.
- Installs the layout without replacing existing user files. Auto-links it as the default menu profile when no default has been configured; **Use 8PM Playnite as menu layout** explicitly selects it otherwise.
- Applies the linked game layout at launch and restores the default after the last tracked game ends, with bounded retries for startup readiness. Existing game links, room settings and controller counts remain intact.
- Adds an extension-owned **8PM PartyNite** button in fullscreen near the top-right, using a runtime WPF adorner or small owned window if unavailable; no Aniki ReMake theme file edits. Ctrl+Shift+J remains the keyboard fallback.
- Includes standalone controller.html and the native input-verification and driver-setup improvements from 0.4.2.

Phone navigation uses Playnite's native controller support. Verify DirectInput/SDL mapping and the fullscreen launcher on your actual theme and QR Controller build. Physical Xbox isolation remains unverified on the user's hardware; disconnect it for the phone-only session, and disable the isolation preference if needed before enabling QR Controller.
