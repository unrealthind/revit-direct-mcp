global using IOPath = System.IO.Path;
using RevitMcpBridge;
using System.Net;

static void Check(bool ok) { if (!ok) throw new Exception("Check failed"); }
Check(BridgeInfo.Version == "0.67.1-D" + args[0]);
#if PRIVATE_TAILNET
try { Endpoint.Load(); throw new Exception("Missing settings must fail closed"); }
catch (FileNotFoundException) { }
var configured = Endpoint.Parse(File.ReadAllText(args[1]));
Check(configured.Local != configured.Peer);
var sandbox = Directory.CreateTempSubdirectory("revit-endpoint-");
var sidecar = Path.Combine(sandbox.FullName,"revit-direct.settings");
try {
    File.WriteAllText(sidecar,"100.64.0.1 100.64.0.2 59000\r\n",new System.Text.UTF8Encoding(false));
    Check(Endpoint.LoadSettings(sandbox.FullName).Port==59000);
    foreach (var prefix in new[]{"\uFEFF", "\u00A0", "\u001C"}) {
        File.WriteAllText(sidecar,prefix+"100.64.0.1 100.64.0.2 59000");
        try { Endpoint.LoadSettings(sandbox.FullName); throw new Exception("Invalid encoding accepted"); }
        catch (FormatException) { }
    }
} finally { File.Delete(sidecar); sandbox.Delete(); }
Console.WriteLine("Private settings accepted; missing file refused");
#else
var configured = Endpoint.Load();
Check(configured.Local.Equals(IPAddress.Loopback) && configured.Peer.Equals(IPAddress.Loopback) && configured.Port == 56742);
Console.WriteLine("Loopback default verified");
#endif
foreach(var bad in new[]{"", "0.0.0.0 100.64.0.2 56742", "100.64.0.1 100.64.0.1 56742", "100.64.0.1 100.64.0.2 65536", "100.64.0.1 100.64.0.2 1234 extra"}) {
    try { Endpoint.Parse(bad); throw new Exception("Unexpected acceptance"); } catch (FormatException) { }
}
var gate=new DirectGate();
long now=Environment.TickCount64;
gate.Arm(now);
Check(gate.Claim(now+90000)==null);
gate.Arm(now);
var ticket=gate.Claim(now);
Check(gate.Valid(ticket) && gate.Claim(now)==null);
gate.Reset(); Check(!gate.Valid(ticket));
Console.WriteLine("Version, invalid profiles and pairing state checks passed");
