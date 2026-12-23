# SocketTest XML

WinForms TCP server/client for .NET Framework 4.6.2. Open SocketTest.sln in Visual Studio. Build and run both projects. Default loopback address is 127.0.0.1. Copy sample XML into Messages/Server or Messages/Client beside the executable. REQUEST and REPORT generate GUIDs; REPLY matches received transaction IDs. Configure response rules in Settings.

Settings errors are logged to SettingsErrors.log when writable. The intermittent COM exception has not been reproduced; Windows build and runtime validation are required.
