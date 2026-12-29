# Revit Direct MCP · D4.1.1

Inspect a Revit 2025 model, capture a plan or sheet, and compare the result after a change. The C# add-in runs inside Revit. A Python server exposes the tools to an MCP client over stdio.

![Ribbon artwork: unpaired, pairing, paired read-only and paired with editing enabled](ribbon.png)

*Ribbon icon states, not a live screenshot.* The first button shows pairing and edit permission separately. Paired is not a heartbeat.

## Try it locally

The default build is **loopback only**. For an explicitly configured private build see [local releases](RELEASE.md). Run both parts on one trusted Windows computer. Do not expose port 56742 to a network. Other local processes could claim an open pairing window. Start with a disposable model and keep editing off.

1. Install Revit 2025, the .NET 8 SDK and Python 3.12 or newer. Close Revit. The project expects Revit under the standard Autodesk installation directory. For a custom install pass `-p:RevitDir=` with the folder containing both Revit API assemblies and a trailing directory separator.
2. From the repository root in PowerShell:

```powershell
dotnet build plugin/RevitMcpBridge.csproj -c Release -p:RevitYear=2025
py -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r server/requirements.txt
```

3. Under `%APPDATA%\Autodesk\Revit\Addins\2025`, place `plugin/RevitMcpBridge.addin` in the root and `plugin/bin/2025/RevitMcpBridge.dll` in the `RevitMcpBridge` subfolder. Do not load another copy of the bridge alongside it. Back up an existing installation outside the Addins tree.
4. Start Revit, open a test copy, then run `.\.venv\Scripts\python.exe console.py`. For an MCP client instead, use the absolute path to that Python executable as the command and the absolute path to `server/direct.py` as its argument. Use only one paired client.
5. Click **Add-Ins → MCP Bridge → Pair Agent**, close the dialog and send the first line within 90 seconds. Enter each line separately in the console:

```jsonl
["pair_revit",{}]
["revit_read",{}]
["revit_read",{"action":"list_documents"}]
["revit_catalog",{"query":"view_snapshot","exact":true}]
```

Confirm the active file and view. Substitute the returned `documentId` below:

```jsonl
["revit_read",{"action":"view_snapshot","params":{"document_id":"<documentId>","width_px":2000}}]
```

Open `imagePath` locally. For a different printable view or sheet pass `view_id`. To compare, pass the prior `snapshotId` as `compare_to` in the same session, keeping the view, scale, image dimensions and crop identical. Captures are temporary local files, not a video stream. Treat them and model metadata as confidential; check your MCP client's data handling before sharing.

## Editing and recovery

- **Allow Editing** enables changes. **Stop Editing** revokes that permission. **Disconnect** ends pairing. In-flight work may finish.
- Check `list_actions` and `revit_catalog` first. Preview with `dry_run: true`, explicit document ID, units and a fresh operation ID. Inspect warnings and the trial commit. Use a new ID for an intentional commit. File operations are not necessarily undoable.
- If interrupted, query `get_operation_status` with the original operation ID and inspect affected elements before doing anything else. Never blindly replay a write. A commit is not a save.

## Verification

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s test -p 'd4_*.py'
```

The public variant was compiled against Revit 2025 references and tested offline for PNG processing and interrupted-call handling. Live ribbon and pairing checks on the loopback build are still needed. Autodesk assemblies, models and project captures are not distributed.

## Attribution and licence

Required Notice: Copyright (c) 2026 Mohamed Ahmed Hamed

Modified Revit MCP bridge. Direct changes include the paired transport, named view filtering, snapshot and comparison workflow, receipt phases and ribbon status artwork. Distributed under the [PolyForm Noncommercial License 1.0.0](LICENSE.md). Commercial use requires a separate licence from the copyright holder.
