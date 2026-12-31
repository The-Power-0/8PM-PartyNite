## 8PM PartyNite Extension 0.4.2 — Native Input Verification Fix

- Fixes the reported input-probe native access violation (exit -1073741819 / 0xC0000005) during DirectInput enumeration with a physical Xbox Elite Series 2 connected. User diagnostics confirmed that the HidHide CLI was installed, its inventory correctly recognized the Bluetooth controller, and all individual and batched read commands succeeded.
- Replaces the managed DirectInput COM/callback bridge with a standalone x64 C++ Windows SDK probe. It reads only the fixed product GUID and independently checks XInput and attached game-controller enumeration, using the same output protocol.
- Adds a native regression self-test that exercises the callback using populated synthetic Elite and phone device records and verifies truncated-record rejection, alongside the actual Windows enumeration smoke test.
- Distinguishes an independent input probe failure from a HidHide CLI failure, reports the command flags and signed/hex exit code, and differentiates access violations from permission failures. Unverified isolation still blocks game launch.
- Retains 0.4.1 driver setup, automatic physical Xbox isolation/restoration, background QR import, saved game links, and all other settings. No extra elevation or scheduled task is installed.

The Windows runner does not have a physical Bluetooth Xbox controller. The callback regression and smoke tests gate publication, but acceptance testing with the user's real controller is still needed.
