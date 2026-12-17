# Revit MCP

Connect Claude / Codex / Gemini or any other AI agent to Revit, describe what you want to do in plain language, and let your coding agent work for you.

## What's in the box?

- **Revit add-in** - Runs a local MCP server in each Revit session.
- **MCP Gateway** - Routes communication between your AI agent and the Revit session you choose.

In this demo, Claude creates floor plans for all 12 levels and applies the same view template to each one.

![Claude processes a floor plan request as Revit switches from a 3D building model to a new floor plan.](docs/images/floor-plans.webp)

## Prerequisites

### If you just want to install and run

- **Autodesk Revit** - versions 2019–2027 on 64-bit Windows.

### If you want to build it yourself

- **Autodesk Revit** - versions 2019–2027. Copy `RevitAPI.dll` and `RevitAPIUI.dll` from each version you want to build for into `Libs\<year>\`.
- **AI agent** - Claude, Codex, Gemini CLI, or another client that supports local MCP servers over stdio. You'll use it to try the integration after building.
- **.NET 10 SDK** - required to build the gateway for all Revit versions.

For the add-in, install the development pack that matches your Revit version.

| Revit version | Required .NET development pack |
| --- | --- |
| 2019–2024 | .NET Framework 4.8 Developer Pack |
| 2025–2026 | .NET 8 Windows Desktop Targeting Pack |
| 2027 | .NET 10 Windows Desktop Targeting Pack |

## Install

Local builds and manual installations use the same folders. The gateway is shared by all Revit versions.

```text
%USERPROFILE%\Documents\Revit-MCP\
├── addins\<year>\RevitMCP.dll
└── gateway\RevitMCP.Gateway.exe
```

Only the registration file goes in `%APPDATA%\Autodesk\Revit\Addins\<year>\RevitMCP.addin`.

### Connect your AI agent

1. **Start the server.** In Revit, go to **Revit MCP → Connection → MCP Server → Start server**. You can do this before opening a model. Closing the control window leaves the server running. To disconnect, reopen it and choose **Stop**.
2. **Configure the gateway.** Replace `<YOUR USERNAME>` with your Windows profile folder name and paste the configuration below into your AI agent's MCP settings. Run the agent under the same Windows account as Revit.

   ```json
   {
     "mcpServers": {
       "revit": {
         "command": "C:\\Users\\<YOUR USERNAME>\\Documents\\Revit-MCP\\gateway\\RevitMCP.Gateway.exe",
         "args": []
       }
     }
   }
   ```

   After the first setup, restart your AI agent.

3. **Start talking to your AI agent.** The gateway automatically detects live Revit sessions on startup.

## Troubleshoot

**Started another Revit session after connecting your AI agent?** Start the MCP server in that Revit session, then ask your agent:

> Refresh my Revit sessions.

Your agent can use `get_live_revit_sessions` to find the new session. You don't need to restart the gateway or your AI agent.

If discovery is empty, confirm the server shows Online and the client runs under the same Windows account. If all ten ports are occupied, free a port and retry. If the client cached only the two gateway tools, call `get_live_revit_sessions` and refresh its tool list. A DLL copy failure usually requires closing the matching Revit process.

To uninstall, close Revit and stop the gateway. Remove the selected year's `RevitMCP.addin` registration file and its `Documents\Revit-MCP\addins\<year>` folder. Remove the shared `gateway` folder and the MCP client entry only after uninstalling the last Revit version.
