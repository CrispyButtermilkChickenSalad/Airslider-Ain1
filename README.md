# Airslider Ain1

A Windows launcher for CHUNITHM and UMIGURI with slider navigation, keyboard
and mouse fallback, and access to your installed slidershim and ChuniLauncher.
Games and controller software are not included.

Download `Airslider.exe` from [Releases](../../releases), then configure the
game and tool paths on the Paths tab. The default paths reflect a `D:\Chuni`
installation and can be changed. See the [wiki](../../wiki) for setup,
controller mapping, lighting, recovery, and troubleshooting.

For UMIGURI, the automatic lighting option temporarily configures its LED
controller and restarts the selected shim in websocket mode on port 7124. It
restores the previous settings when the tracked game process tree exits. Save
any unsaved shim settings before launching. Physical input, air, and lighting
still need to be verified on your hardware.

Build on Windows with `powershell -NoProfile -ExecutionPolicy Bypass -File
build.ps1`. The .NET Framework compiler included with Windows is required;
there are no external packages.
