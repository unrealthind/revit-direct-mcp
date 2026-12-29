# D4.1.1 | Local release process

One checkout, one VERSION, two transport profiles. No hosted pipelines. Keep the older installed release available until the replacement passes Revit checks. Never commit private configuration, user data or build products.

## Plan and acceptance

1. Consolidate the Revit 2025 add-in, icon assets, MCP connector and offline tests. Keep D4 protocol 4, command names, permission checks and existing add-in ID. Private machines no longer require a source fork.
2. Separate machine settings. LOCAL ignores sidecars and always binds to loopback. PRIVATE takes only a specific 100.64.0.0/10 IPv4 pair and an unprivileged TCP port. The sidecar is not an authentication secret; it still contains private network information. Do not share it or its ZIP. The subnet check does not establish identity or encryption. Use a trusted Tailscale network, restrict the inbound firewall and tailnet policy to the authorized peer and port, and trust only that host during the claim window. Never forward the port publicly.
3. Run local tests and package. From the repository root use the Python environment from the README and a .NET 8 SDK with the Windows targeting pack. Supply the folder containing the Revit 2025 reference DLLs. The packager does not install, tag, publish or push.

```powershell
.\.venv\Scripts\python.exe tools/package.py --refs 'C:\Program Files\Autodesk\Revit 2025'
```

For a private upgrade, create a restricted folder **outside Git**. Put a single ASCII line in `revit-direct.settings`, using three space-separated values: Revit host IPv4, agent host IPv4, TCP port. Both computers need the same file. Use port 56742 to keep the previous connector compatible. Add `--private-settings <absolute-path-to-settings>` to the command above. The LOCAL upgrade ZIP goes to dist; PRIVATE goes next to the supplied settings. These are upgrades, not complete installations. Retain the existing add-in manifest. Do not run both builds concurrently in one checkout.

4. Follow UPGRADE.txt. The private DLL loads settings beside itself at listener startup. The Python process reads `REVIT_DIRECT_CONFIG` (absolute path to the settings file) at startup. Set that variable only in the private launcher; leave unset for LOCAL. Launch `console.py` or `server/direct.py` with that environment. Changing endpoints requires restarting both processes. Neither pairing material nor project contents belong in this file.
5. Verify inside Revit with editing off: version and endpoint, Pair Agent, document identity, list actions, active sheet and explicit plan/3D captures, unchanged active view and model state. Check disconnect. Keep Windows acceptance separate from offline tests. A successful package is not a live Revit result.
6. Review the staged diff and allowlist. Keep commits and version tags local until publication is authorized. Never attach a private ZIP to a public release.
