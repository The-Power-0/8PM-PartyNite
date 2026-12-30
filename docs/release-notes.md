PowerPad 0.1.1 addresses the first real-world report from Aniki ReMake: the session toggle worked, but the transparent dialog mixed with game artwork and its feedback was unreadable.

- Independent opaque WPF window; explicit button templates and readable text/fields, split into Session & QR, Game profiles, and Settings & diagnostics.
- Action feedback stays visible at the bottom instead of disappearing down a scroll view.
- More robust top-level window discovery for the verified QR Controller installation, including minimized windows.
- Open QR Controller temporarily minimizes Playnite and closes the PowerPad panel only after successful foreground activation. Return to Playnite via Alt+Tab and reopen PowerPad.
- Show & scan QR temporarily foregrounds the verified QR Controller window, captures its visible bounds, decodes the actual QR, and restores Playnite. Background capture and pasted URL remain available. No screenshots or join URLs are persisted.
- Diagnostic report with process status, window visibility and accessibility control names, plus copy button.
- Session lifecycle behavior is unchanged: enabling/disabling the session controls process lifetime, games do not.

The Windows build and session tests run before release. Actual QR Controller rendering, profile accessibility, and Aniki-specific controller focus still require local validation. If the QR is not on the QR Controller window, open its join screen first. If automatic profile switching cannot discover a profile, send the diagnostic report; do not guess profile names.
