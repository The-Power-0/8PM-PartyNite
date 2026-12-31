## 8PM PartyNite Extension 0.2.1 — Live Room Controls

- A live Secure Lobby / Open Room toggle is now available in the session panel.
- Explicit startup room preferences are reapplied after QR Controller initializes, rather than relying only on its saved config.
- The live operation uses the accessible native control and checks the resulting setting. If the control cannot be identified uniquely or verified, it reports the failure instead of guessing.
- Background QR import is the sole import option; foreground scanning and pasted join URLs have been removed.
- Existing settings, count adjustment, profile discovery and minimized startup are preserved.

Windows build and automated session tests gate publication. Background import and controller count were confirmed by the user on 0.2.0. The new live room control requires a real-machine acceptance test.
