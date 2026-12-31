# Xbox host controller isolation

Use one physical Xbox Series X|S or Xbox Elite Series 2 controller to navigate Playnite, and use eight QR Controller **DirectInput** devices for gameplay. The physical pad is reserved by default when the party session is enabled.

1. Install the official [HidHide driver and CLI](https://github.com/nefarius/HidHide/releases/latest). Complete any Windows reboot required by the installer. PartyNite does not install drivers or change Windows security settings.
2. Close HidHide Configuration Client. Connect only one supported physical Xbox controller (Bluetooth is supported by known Microsoft device IDs; the same supported USB models can be detected).
3. Open PartyNite and enable **Reserve the physical Xbox controller for Playnite**, then enable phone controllers.
4. Check the **Host controller isolation** status. If the driver applied rules but the game-facing probe still sees the Xbox, power it off and back on and use **Check / restore Xbox access**. PartyNite cancels game startup until the game-facing probe is clear. A configuration readback alone is not considered sufficient.
5. When ending the party session, disable phone controllers. PartyNite removes the instance paths and application rule it added and restores the previous cloak state where safe. If Windows needs a device stack refresh, reconnect the Xbox controller to make it usable in other games again.

Existing unrelated HidHide apps/hidden devices or inverse mode are incompatible with the strict reservation policy. PartyNite refuses to alter those profiles. Back up/review the configuration yourself rather than clearing it blindly. The separate probe must not be added to HidHide's application list. Playnite permits the selected host controller; the official HidHide management clients may also access it.

The reservation is intended for DirectInput QR Controller sessions only. All XInput slots must be empty from the game-facing probe. If you change to virtual Xbox/XInput phone layouts, disable reservation before starting the session. The physical Xbox model and all its reported companion instance paths are explicitly targeted; unrelated virtual devices are not changed.

For recovery after forced termination, restart Playnite; it restores the owned rule journal before resuming any remembered party session. The panel's **Check / restore Xbox access** also removes pending owned rules when the session is off. If Playnite cannot be started, review the HidHide Configuration Client and remove only the host Xbox's temporary rules (or disable cloaking if you do not use any other HidHide profile), then reconnect the controller. No device paths are sent outside the PC.

Known limits: HidHide is a device filter, not a universal input firewall. Raw Input, external remappers, open handles in already-running games, and transport/driver differences can affect isolation. Fresh Playnite-launched games are checked using a separate XInput and DirectInput process; games started outside Playnite are not launch-gated. Test both Xbox models with your games before relying on it at a party. No phone-controller counts are changed by isolation.
