# Revit MCP add-in and gateway

A single MCP client configuration should let users discover running Revit sessions, check the active model and run trusted C# in a selected session. The add-in must verify the intended document before execution and return the result to the requesting client.

Support Revit 2019–2027 with a separate build for each year. Keep the gateway independent of the installed Revit versions.

## Coding convention

**No comments in code.** This applies to the add-in, gateway, shared code, tests and WebView2 assets. Keep design explanations in project documentation.

## Project structure

See [README.md](README.md) for build commands, client configuration, deployment and trust boundaries.

```text
Revit-MCP/
├── RevitMCP.sln
├── Shared/
│   ├── DebugDeployment.props
│   ├── Protocol.cs
│   └── RevitSession.cs
├── RevitMCP.Gateway/
│   ├── RevitMCP.Gateway.csproj
│   ├── Program.cs
│   ├── SessionDiscovery.cs
│   └── SessionToolsList.cs
├── RevitMCP/
│   ├── RevitMCP.csproj
│   ├── RevitMCP.addin
│   ├── App.cs
│   ├── Build/
│   │   ├── RevitVersions.props
│   │   └── DeployRevitAddin.targets
│   ├── Server/
│   │   ├── McpServer.cs
│   │   └── ToolsList.cs
│   ├── Execution/RevitDispatcher.cs
│   ├── Tools/
│   │   ├── RevitTool.cs
│   │   ├── StatusTool.cs
│   │   └── RunCodeTool.cs
│   ├── CodeExecution/RoslynCompiler.cs
│   └── UI/
│       ├── ControlWindow.cs
│       ├── Icons/mcp.png
│       └── Web/
│           ├── index.html
│           ├── styles.css
│           └── app.js
└── RevitMCP.Tests/
    ├── RevitMCP.Tests.csproj
    ├── Program.cs
    └── RevitStubs.cs
```

The add-in registers exactly two tools across all nine Revit versions. Gateway discovery tools are registered separately.

## Revit build configurations and deployment

Use one SDK-style x64 WPF add-in project. Each solution configuration selects one Revit year, one framework and one matching pair of Autodesk assemblies. Building all supported years requires nine builds per mode, even where several years share a framework.

| Revit | Debug | Release | Target framework |
| --- | --- | --- | --- |
| 2019 | `Debug-Revit2019` | `Release-Revit2019` | `net48` |
| 2020 | `Debug-Revit2020` | `Release-Revit2020` | `net48` |
| 2021 | `Debug-Revit2021` | `Release-Revit2021` | `net48` |
| 2022 | `Debug-Revit2022` | `Release-Revit2022` | `net48` |
| 2023 | `Debug-Revit2023` | `Release-Revit2023` | `net48` |
| 2024 | `Debug-Revit2024` | `Release-Revit2024` | `net48` |
| 2025 | `Debug-Revit2025` | `Release-Revit2025` | `net8.0-windows` |
| 2026 | `Debug-Revit2026` | `Release-Revit2026` | `net8.0-windows` |
| 2027 | `Debug-Revit2027` | `Release-Revit2027` | `net10.0-windows` |

### Build selection

- Declare all 18 configurations in the solution and add-in project. Centralize the mapping in `RevitMCP/Build/RevitVersions.props`. Resolve `RevitYear` and build mode before restore. Reject unknown years or mismatched frameworks before deployment.
- Set `DEBUG`, debugging symbols and optimization explicitly for custom modes. Derive year symbols such as `REVIT2025` from the selected year for API differences. Map the standalone gateway to ordinary Debug or Release independently of the Revit framework.
- Read `RevitAPI.dll` and `RevitAPIUI.dll` from `Libs/<year>/` under the solution root. Both are compile-time references with `Private=false`. Check that both exist and match the selected year. Exclude both DLLs from deployment packages.
- Isolate output and intermediate files by configuration and framework. Restore with the same configuration used for compilation. Verify .NET Framework 4.8 is installed on older hosts and test WebView2 across all three targets.

### Manifest destinations

Use the four-digit year as the folder name. Select the installation scope independently of Debug or Release. The 2027 change affects machine-wide registration only.

| Scope | Revit years | Manifest directory |
| --- | --- | --- |
| Current user | 2019–2027 | `%APPDATA%\Autodesk\Revit\Addins\<year>\` |
| All users | 2019–2026 | `%ProgramData%\Autodesk\Revit\Addins\<year>\` |
| All users | 2027 | `%ProgramFiles%\Autodesk\Revit\Addins\2027\` |

### Copy after a successful build

1. Implement `DeployRevitAddin` in `RevitMCP/Build/DeployRevitAddin.targets` with MSBuild directory and copy tasks. Default local builds to current-user deployment. Allow explicit all-users installation with sufficient permissions. Skip deployment for design-time builds, CI and `-p:SkipAddinDeploy=true`.
2. For current-user Debug builds, copy the add-in to `%USERPROFILE%\Documents\Revit-MCP\addins\<year>\` and the gateway to `%USERPROFILE%\Documents\Revit-MCP\gateway\`. Share the root through `Shared/DebugDeployment.props`. Preserve WebView2 files, web assets and dependencies. Exclude Autodesk API binaries.
3. Write `RevitMCP.addin` in the year-specific Revit registration directory. Current-user Debug manifests use the absolute path to the DLL in Documents. Release and machine-wide builds keep the relative `RevitMCP\RevitMCP.dll` layout. The last deployment selects the active build for that year and scope.
4. Log year, framework, scope and resolved paths. Report locked files or denied access as deployment failures. Never silently switch scope or year.

## Gateway and session discovery

Configure the MCP client once to launch `RevitMCP.Gateway` over stdio. Each running Revit add-in owns a separate loopback HTTP listener. The gateway discovers those listeners and routes each tool call to the session the client selects. It needs no listening port of its own.

```text
MCP client ── stdio ── RevitMCP.Gateway
                       ├── HTTP localhost:5500 ── Revit session A
                       └── HTTP localhost:5501 ── Revit session B
```

### Port allocation in the add-in

- **Default port 5500.** Define the first port and a count of ten in `Shared/RevitSession.cs` so the add-in and gateway both use **5500–5509 inclusive**.
- On every Start, try to bind the actual loopback listener in ascending order. Keep the first successful listener open.
- Dispose of failed attempts. Skip occupied ports and report unexpected startup errors accurately. If the range is full, stay offline, show the range and offer Retry. Release the listener on Stop and shutdown.
- Serve a typed discovery snapshot at `GET /` and accept MCP calls at `POST /`. Include the marker `Revit MCP Server`, session ID, bound port, Revit and add-in versions, process ID, document title and path, busy state, running tool and start time. Refresh model data in a valid Revit callback.

### Discovery and routing in the gateway

1. Handle initialization locally even when no sessions are running. Keep stdout for protocol traffic and send diagnostics to stderr.
2. Check all ten loopback ports concurrently, including those after a gap. Allow 1.5 seconds per probe and reuse results for up to three seconds. Ignore unrelated services, malformed responses and mismatched ports. Route calls to the address that answered the probe.
3. Each client begins by calling `get_live_revit_sessions` to refresh the session list. It can then inspect a specific session with `get_tools_list` before choosing a tool. Both discovery tools remain available when Revit is closed.
4. For MCP `tools/list`, merge the tool lists from reachable sessions by tool name. Flag differences in availability or input schemas across builds. Add required `revit_session` to the schemas presented to gateway clients. The add-in accepts only the tool’s own inputs.
5. Resolve the selected session, strip `revit_session` from the tool arguments and forward only to that listener. On a lookup miss, rescan once. Return refreshed choices for missing, ambiguous or stale targets. Never silently switch sessions or replay a dispatched call after a timeout.
6. Assign a fresh session ID whenever a listener starts. Send the expected session and document identity separately from tool inputs. The add-in checks both immediately before execution so a recycled port or document switch cannot redirect queued work.

## Responsibilities

- **App and command** own the add-in lifecycle. Construct services explicitly, create the external event in a valid Revit context and dispose of resources on shutdown.
- **Server** accepts local HTTP requests, dispatches MCP methods and looks up tools by name. Use the add-in `ToolsList` class for both discovery and execution. Reject duplicate names at registration.
- **Protocol** defines JSON-RPC envelopes, initialization, capabilities, tool listings, call results and errors. Keep raw JSON at the protocol boundary until the selected tool determines the argument type.
- **Execution** owns the request queue and external event. It supplies the current `UIApplication` to a tool and returns a typed result to the waiting caller.
- **Tools** define metadata, typed inputs and results. Generate the advertised input schema from the same contract used to validate calls.
- **Results** contain plain data that can be serialized after the Revit callback returns. Keep live Revit API objects inside the callback.
- **UI** uses WebView2 with local HTML, CSS and vanilla JavaScript. Closing the window leaves the server running.

## Control window

Use a dedicated **Revit MCP** ribbon tab with a **Connection** panel and an **MCP Server** button. Embed the 32 × 32 MCP PNG at 96 DPI and provide a 16px small image. Allow the command with no active document.

Use a single modeless WPF window owned by Revit. WPF hosts WebView2 and handles window lifetime. Keep the visible controls in the web page. Ship the three web files with the add-in, without a frontend build step, remote fonts or a component library.

The [interactive preview](RevitMCP/UI/Web/index.html) simulates the server when opened directly in a browser. Inside WebView2, the page uses the host bridge and displays the bound endpoint.

### Minimal design system

Use a 420 × 300 dark control window. Put the server state and action beside a layered SVG floor plan. Keep the endpoint and copy control in a separate footer. The graphic brightens when the server is online and hides in very narrow windows.

| Element | Decision |
| --- | --- |
| Type | Segoe UI with 36px status, 17px title, 14px controls and 12px labels. Use Consolas for the endpoint. |
| Layout | 26px side insets, 42px main action, 38px copy control and 10px corners. |
| Color | Dark green #0F3020 is the primary surface, #071510 the base and #66CC99 the high-contrast action and focus accent. |
| Status | Pair Offline with a muted dot and Online with a glowing mint dot. Display Starting or Stopping during transitions. |
| Motion | Float the three platforms 4px up and down over seven seconds, staggered by 0.8 seconds. Keep the grid fixed and respect reduced motion preferences. |
| Layer visibility | Clip each lower platform along the underside of the platform above it. Move the SVG clip path in sync with the upper platform so the glass stays translucent without lower edges showing through. |
| Actions | Mint Start server button, outlined Stop server button and a copy icon with an accessible name. |
| Feedback | Disable repeated requests during transitions. Announce status changes and copy results. Show actionable errors inline and keep keyboard focus visible. |

### Host interaction

1. On open, focus the existing window or create one. Request the latest server snapshot when the local page is ready.
2. Accept only known messages from the bundled page. The page can request status, start or stop. Keep this channel separate from MCP tool calls.
3. The host publishes state, the actual bound endpoint and any user-facing error. Render host text as plain text. Only show Online and enable copying after binding succeeds. Clear the endpoint when offline.
4. On close, detach subscriptions. Reopening reads fresh state. On Revit shutdown, dispose of the WebView2 control and stop the server.

## Request flow inside the add-in

1. The HTTP listener accepts a request. The MCP dispatcher validates the JSON-RPC envelope and routes the method.
2. Handle initialization, protocol ping and tool discovery without accessing the Revit model.
3. For a tool call, resolve the name, validate arguments and deserialize them into the tool's input type. Reject invalid input before enqueueing work.
4. If the tool needs Revit, queue the request, raise an `ExternalEvent` and await completion asynchronously.
5. In `IExternalEventHandler.Execute`, check document availability, run the tool synchronously and capture the result as plain data.
6. Complete the waiting request, serialize the MCP response and preserve the original request ID. Distinguish protocol errors from tool execution failures.

Read and modify the model only inside a valid Revit API callback on the main thread. Resolve the active document inside the callback and verify its identity even if the document title has stayed the same.

### Queue behavior

- Concurrent calls receive their own results. A pending or rejected event cannot leave a caller waiting indefinitely.
- Skip canceled or expired requests before execution. A client timeout alone does not stop an operation already running in Revit.
- Handle missing or changed documents explicitly. The dispatcher accepts one pending code invocation per instance. Concurrent code calls receive a busy error.
- On shutdown, stop accepting requests, resolve outstanding callers and release the listener and external event.

## Revit server tools

The add-in advertises exactly `status` and `run_code` through `tools/list`. The MCP protocol method `ping` remains available for transport checks. The gateway adds `revit_session` for routing and removes it before dispatch.

### `status`

Confirm that the selected Revit session is responding and identify its current model. This tool accepts an empty object and reads the latest session snapshot without waiting behind queued code. The snapshot is updated from valid Revit callbacks and the dispatcher's activity state.

Return a typed `RevitSession` with success, session ID, Revit version, add-in version, bound port, active document title, busy state and UTC snapshot timestamp. A null title means no document is open. A busy session can still respond to a status check.

### `run_code`

Accept a typed `RunCodeRequest` with one required nonblank string, `code`. The input is a C# method body. Expose `uiApp` and the active document `doc` to the snippet. Require an explicit Revit transaction for document changes.

1. Authorize the caller before compilation. Treat submitted C# as trusted in-process code with the privileges of the Revit process.
2. Wrap the snippet and compile it with Roslyn against the selected host's runtime and API references outside the Revit callback. Return compilation diagnostics with snippet-relative line numbers on failure.
3. Queue successful compilations through the shared external event dispatcher. Recheck the intended session and document immediately before invocation. Reject a missing or changed document.
4. Capture serializable results inside the callback. Return a typed `RunCodeResult` with success, result, elapsed milliseconds and any diagnostics or runtime error. Never retry an uncertain execution automatically.

Package Roslyn with the add-in for each framework. Keep the compiler out of the gateway.

## Transport and access

- Use Newtonsoft.Json for the shared JSON-RPC transport across all three add-in targets and the gateway.
- Start the server manually and accept only loopback traffic. Reject requests carrying a browser origin.
- Sign requests and responses with a fresh key for each listener. Reject unsigned, expired or replayed requests.
- Treat access to the session key as permission to run code with the Revit user's privileges. Document this trust boundary in the client setup guide.

## Acceptance criteria

### Builds and installation

- All 18 configurations build with the selected framework and matching Autodesk references. Each configuration has its own output directory.
- Each year and installation scope produces a manifest that resolves to the deployed DLL. Verify both sides of the 2027 machine-wide path change.
- A clean installation loads the ribbon, WebView2 assets and Roslyn dependencies on each supported Revit version. The gateway launches over stdio without a fixed port argument.
- The installation guide covers setup, client configuration, diagnostics and removal.

### Session discovery and routing

- The gateway initializes with no running Revit instances and refreshes the tool list when sessions appear.
- Two instances starting together acquire distinct ports. Test occupied ports, unrelated listeners, range exhaustion, retry and port reuse.
- A client can retrieve the correct document title from each session without changing its configuration. Differences in available tools and schemas are visible.
- Stale session IDs, recycled ports, closed sessions and document switches never redirect calls to another target.

### Tools and model access

- Each add-in advertises exactly two tools. Validate their schemas, malformed requests, notifications, unknown tools and invalid arguments.
- `status` reports the selected session while busy and when no document is open.
- A read-only `run_code` call returns a value from the intended model on each supported Revit version. Verify compiler diagnostics, runtime errors and rejection of unauthorized calls.
- A new .NET wrapper for the same open document preserves its identity. Replacing the document with another of the same title invalidates queued work.
- Cancellation, rejected events, queue timeouts and shutdown resolve waiting calls without starting expired work.

### Control window

- The ribbon command works with or without an open model. Reopening the window reflects the current server state.
- Start, Stop, Retry and Copy work with the actual bound endpoint. Verify keyboard navigation, display scaling and reduced motion.
