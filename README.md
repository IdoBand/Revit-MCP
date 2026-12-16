# Revit MCP

A Windows x64 Revit add-in and a standalone stdio gateway. Each Revit process starts its own local server on demand. One gateway can reach multiple Revit years.

## Install

1. Close the target Revit application. Extract the matching `RevitMCP-<year>.zip` directly into `%APPDATA%\Autodesk\Revit\Addins\<year>\`. The directory should contain `RevitMCP.addin` and its sibling folder `RevitMCP\`. Install the WebView2 Evergreen Runtime and the target runtime listed below.
2. Extract `RevitMCP.Gateway.zip` into a stable directory such as `C:\Tools\RevitMCP.Gateway`. Keep the executable and its dependencies together. The gateway needs the x64 .NET 10 runtime and runs as the same Windows user as Revit.
3. Open the **Revit MCP** ribbon tab. In the **Connection** panel, choose **MCP Server → Start server**. You can start the listener before opening a model. Closing the control window leaves the listener running. Reopen it and choose Stop to disconnect.
4. Configure your client's stdio server entry. Substitute your actual executable path.

```json
{
  "mcpServers": {
    "revit": {
      "command": "C:\\Tools\\RevitMCP.Gateway\\RevitMCP.Gateway.exe",
      "args": []
    }
  }
}
```

The client launches the gateway. No URL or port argument is needed. The endpoint shown in Revit is an authenticated internal endpoint. Ordinary browser requests receive HTTP 403.

## Use

- Call `get_live_revit_sessions` with `{}` to refresh sessions. Copy the selected `sessionId` into `revit_session` for subsequent calls.
- Call `get_tools_list` to inspect that session. MCP `tools/list` also returns the merged tool list.
- Call `status` with `{"revit_session":"<id>"}` for the latest snapshot. An idle Revit instance can report a null document title. If the session or document changes, refresh sessions before running more code.
- Call `run_code` with `{"revit_session":"<id>","code":"return doc.Title;"}`. Supply a synchronous C# method body using `uiApp` and `doc`. Return plain data. Open and finish explicit Revit transactions for edits.

**Only enable this server for trusted clients and trusted code.** Roslyn runs C# in the Revit process with the Windows user's permissions. There is no sandbox or per-call confirmation. Other processes with access to the user's session keys can also submit calls. Keep client approval controls enabled for `run_code`. A timeout cannot interrupt code already executing in Revit. Check the model before repeating an uncertain operation.

Each listener uses a random key stored in `%LOCALAPPDATA%\RevitMCP\Sessions` until Stop. The gateway and listener sign requests and responses. Keep the Windows profile private. A session ID is a routing identifier. Refresh it after restarting a server.

## Build from source

Use a Windows .NET SDK supporting .NET 10, the .NET 8 and 10 Windows Desktop targeting packs and the .NET Framework 4.8 developer pack. Put matching `RevitAPI.dll` and `RevitAPIUI.dll` files under `Libs\<year>\` for each year you build. These references stay local.

| Revit | Add-in target |
| --- | --- |
| 2019–2024 | net48 |
| 2025–2026 | net8.0-windows |
| 2027 | net10.0-windows |

Choose `Debug-RevitYYYY` or `Release-RevitYYYY` in `RevitMCP.sln`. A current-user Debug solution build copies the add-in and gateway into these locations.

```text
%USERPROFILE%\Documents\Revit-MCP\
├── addins\<year>\RevitMCP.dll
└── gateway\RevitMCP.Gateway.exe
```

Point the MCP client's command at the gateway executable above. Revit discovers the generated `%APPDATA%\Autodesk\Revit\Addins\<year>\RevitMCP.addin` manifest, which contains the absolute DLL path. Each year shares one registration between Debug and Release, so the latest deployment selects the active build. Release and explicit all-users installations retain the packaged layout. Override the Debug root with `-p:DebugDeployRoot="D:\Revit-MCP"` for redirected Documents folders. Close the matching Revit instance and stop any running Debug gateway before replacing locked files.

Use the following commands for a build without installation and a separate gateway publish.

```powershell
dotnet build RevitMCP.sln -c Release-Revit2025 -p:SkipAddinDeploy=true
dotnet publish RevitMCP.Gateway -c Release -o .build/Gateway
```

For deployment, close the matching host first. Replace 2025 with the selected year.

```powershell
dotnet build RevitMCP -c Release-Revit2025
```

Use `-p:DeployScope=AllUsers` for machine-wide installation with appropriate privileges. That destination is `%ProgramData%\Autodesk\Revit\Addins\<year>` through 2026 and `%ProgramFiles%\Autodesk\Revit\Addins\2027` for 2027. Avoid installing both scopes for one year.

## Verify and troubleshoot

Run `dotnet run --project RevitMCP.Tests -c Release` with ports 5500–5509 free and all Revit MCP servers stopped. The test executable starts the real gateway and HTTP listeners with simulated Revit objects and events. It exercises actual Roslyn compilation. It does not require an open Revit document.

For a host smoke test, verify the ribbon button loads, open the control window twice, start the server, run `status` and return the document title through `run_code`. Switch models and verify the old selection is rejected. Refresh sessions, then stop and restart the listener.

If discovery is empty, confirm the server shows Online and the client runs under the same Windows account. If all ten ports are occupied, free a port and retry. If the client cached only the two gateway tools, call `get_live_revit_sessions` and refresh its tool list. A DLL copy failure usually requires closing the matching Revit process.

To uninstall, stop the listener and close Revit. Remove only the installed `RevitMCP.addin` and its sibling `RevitMCP` folder from the selected year and scope. Remove the client entry and extracted gateway directory when no longer required.
