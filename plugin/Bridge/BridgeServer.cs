using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace RevitMcpBridge;

// Single-session pinned transport; pairing material lives only in memory.
internal static class BridgeServer
{
    // How long a request may WAIT for Revit's main thread. Once a handler has started it is never abandoned,
    // so this is not a limit on how long an edit or the permission dialog may take.
    private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(30);
    private const int MaxRequestChars = 4 * 1024 * 1024;        // 4 MB per request line (large edit batches)
    private const int IdleTimeoutMs = 10 * 60 * 1000;           // idle connections are dropped
    private const int MaxConnections = 16;
    private static readonly SemaphoreSlim BusyReplies = new SemaphoreSlim(MaxConnections, MaxConnections);
    private static int _connections;
    private static readonly int Pid = CurrentPid();

    private static int CurrentPid()
    {
        using (var p = Process.GetCurrentProcess()) return p.Id;
    }

    private static Endpoint endpoint;
    internal static string PeerLabel => endpoint?.Peer.ToString() ?? "offline";
    private static TcpListener _listener;
    private static volatile bool _running;
    private static readonly DirectGate Gate = new();
    private static string _revitVersion = "";
    private static DateTime _startedUtc;

    public static int Port => _listener?.LocalEndpoint is IPEndPoint ep ? ep.Port : 0;
    public static bool Running => _running;
    internal static string PairState => Running ? Gate.State : "offline";

    public static void Start(string revitVersion)
    {
        if (_running) return;
        Gate.Reset();
        _revitVersion = revitVersion;
        _startedUtc = DateTime.UtcNow;
        endpoint = Endpoint.Load();
        var listener = new TcpListener(endpoint.Local, endpoint.Port);
        listener.ExclusiveAddressUse = true;
        listener.Start();
        _listener = listener;
        _running = true;
        new Thread(AcceptLoop) { IsBackground = true, Name = "Revit Direct accept" }.Start();
    }
    public static void Arm() => Gate.Arm(Environment.TickCount64);
    public static void Disconnect() => Gate.Reset();
    public static void Stop() {
        _running = false;
        Gate.Reset();
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }
    public static string Describe() => !Running ? "Not listening. Check bridge configuration and close any second Revit session." :
        $"Revit Direct 2025 / {BridgeInfo.Version} on {endpoint.Local}:{Port}\nOnly {PeerLabel} • {Gate.State}\nEditing: {(WriteGate.Granted ? "allowed" : "off")}";

    private const int MaxAcceptFailures = 50;   // in a row

    private static void AcceptLoop()
    {
        var listener = _listener;
        int failures = 0;
        while (_running && listener != null)
        {
            TcpClient client;
            try
            {
                client = listener.AcceptTcpClient();
                if (client.Client.RemoteEndPoint is not IPEndPoint ep || !endpoint.Peer.Equals(ep.Address)) { client.Dispose(); continue; }
                failures = 0;
            }
            catch (SocketException ex) when (_running && failures < MaxAcceptFailures)
            {
                // A single connection that failed before it was accepted (reset by the caller, no buffers for a moment)
                // must not end the bridge for the rest of the Revit session: note it, wait briefly, keep listening.
                failures++;
                if (failures == 1) Audit.Write("bridge_accept_error", new { error = ex.SocketErrorCode.ToString() });
                Thread.Sleep(Math.Min(1000, 20 * failures));
                continue;
            }
            catch (Exception ex)
            {
                if (_running)
                {
                    // Not a shutdown: stop cleanly, so the MCP server reports "not reachable" at once instead of
                    // waiting on a port that still accepts connections but is no longer served.
                    Audit.Write("bridge_stopped", new { error = ErrorText(ex) });
                    Stop();
                }
                break;
            }
            if (Interlocked.Increment(ref _connections) > MaxConnections)
            {
                Interlocked.Decrement(ref _connections);
                // say why instead of dropping the connection: the caller can retry when Revit has caught up.
                // The request is drained before the socket closes, so the reply is not lost to a reset.
                var busy = client;
                if (!BusyReplies.Wait(0))
                {
                    // No slot to wait for the request: still say why, without waiting for anything.
                    try
                    {
                        using (busy)
                        {
                            var s = busy.GetStream();
                            s.WriteTimeout = 200;
                            byte[] reply = new UTF8Encoding(false).GetBytes(Error(null, "Revit is busy: too many bridge connections at once. Nothing was run; retry shortly.") + "\n");
                            s.Write(reply, 0, reply.Length);
                            busy.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
                        }
                    }
                    catch { /* the caller went away */ }
                    continue;
                }
                if (!ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        using (busy)
                        {
                            var s = busy.GetStream();
                            s.WriteTimeout = 2000;
                            s.ReadTimeout = 2000;
                            byte[] reply = new UTF8Encoding(false).GetBytes(Error(null,
                                $"Revit is busy: {MaxConnections} bridge connections are already open (a command or dialog may be holding Revit). Nothing was run; retry in a moment.") + "\n");
                            s.Write(reply, 0, reply.Length);
                            s.Flush();
                            busy.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
                            var sink = new byte[8192];
                            int total = 0, n;
                            var drain = Stopwatch.StartNew();
                            while (drain.ElapsedMilliseconds < 2000 && total < MaxRequestChars && (n = s.Read(sink, 0, sink.Length)) > 0) total += n;
                        }
                    }
                    catch { /* the caller went away */ }
                    finally { BusyReplies.Release(); }
                })) { BusyReplies.Release(); busy.Close(); }
                continue;
            }
            try
            {
                var thread = new Thread(() =>
                {
                    try { HandleClient(client); }
                    finally { Interlocked.Decrement(ref _connections); }
                }) { IsBackground = true, Name = "RevitMcpBridge client" };
                thread.Start();
            }
            catch (Exception)
            {
                // The thread never started (out of memory / handles): give the slot and the socket back.
                Interlocked.Decrement(ref _connections);
                client.Close();
            }
        }
    }

    private static void HandleClient(TcpClient client)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = IdleTimeoutMs;
                stream.WriteTimeout = IdleTimeoutMs;
                var utf8 = new UTF8Encoding(false);
                var reader = new StreamReader(stream, utf8, false, 16 * 1024);
                string line;
                try
                {
                    while (_running && (line = ReadLine(reader, stream)) != null)
                    {
                        if (line.Length == 0) continue;
                        byte[] reply = utf8.GetBytes(Handle(line) + "\n");
                        stream.Write(reply, 0, reply.Length);
                        stream.Flush();
                    }
                }
                catch (InvalidDataException)
                {
                    // Tell the caller why instead of dropping the connection. The rest of the line is then read and
                    // thrown away for a moment (as for the busy reply in AcceptLoop): closing a socket that still
                    // holds unread data resets it, and the reset can reach the caller before the reply does.
                    stream.WriteTimeout = 2000;
                    stream.ReadTimeout = 1000;
                    byte[] reply = utf8.GetBytes(Error(null, $"request too large (limit {MaxRequestChars / (1024 * 1024)} MB per request); split the batch") + "\n");
                    stream.Write(reply, 0, reply.Length);
                    stream.Flush();
                    try
                    {
                        client.Client.Shutdown(SocketShutdown.Send);
                        var sink = new byte[8192];
                        var drain = Stopwatch.StartNew();
                        int total = 0, n;
                        while (drain.ElapsedMilliseconds < 1000 && total < MaxRequestChars && (n = stream.Read(sink, 0, sink.Length)) > 0) total += n;
                    }
                    catch { /* the caller already closed */ }
                }
            }
        }
        catch { /* client went away, sent too much or was idle too long; nothing to report */ }
    }

    /// <summary>One request line, refusing anything longer than MaxRequestChars. Null when the connection closed.</summary>
    private static string ReadLine(StreamReader reader, NetworkStream stream)
    {
        var sb = new StringBuilder();
        stream.ReadTimeout = IdleTimeoutMs;
        int c = reader.Read();
        if (c < 0) return null;
        const int frameMs = 60000;
        var elapsed = Stopwatch.StartNew();
        long nextUpdate = 0;
        while (c >= 0)
        {
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            sb.Append((char)c);
            if (sb.Length > MaxRequestChars) throw new InvalidDataException("request too large");
            long ms = elapsed.ElapsedMilliseconds;
            if (ms >= nextUpdate)
            {
                if (ms >= frameMs) throw new IOException("Request frame timed out.");
                stream.ReadTimeout = (int)(frameMs - ms);
                nextUpdate = ms + 100;
            }
            c = reader.Read();
        }
        return null;
    }

    private static string Handle(string line)
    {
        string reqId = null;
        string method;
        Obj args;
        string credential;
        try
        {
            if (!(Json.Parse(line) is Obj root)) return Error(reqId, "invalid JSON request");
            if (root.TryGetValue("id", out var id)) reqId = Text(id);
            if (Str(root, "method") == "pair_direct") {
                var ticket = Gate.Claim(Environment.TickCount64);
                if (ticket == null) return Error(reqId, "Pair Agent in Revit first.");
                return Json.Write(new Obj { ["ok"]=true, ["token"]=ticket, ["pid"]=Pid, ["direct"]="D4", ["protocol"]=4, ["revit"]=_revitVersion });
            }
            credential = Str(root, "token");
            if (!Gate.Valid(credential)) return Error(reqId, "unauthorized");
            method = Str(root, "method") ?? "";
            args = Sub(root, "params") ?? new Obj();
        }
        catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
        {
            return Error(reqId, "invalid JSON request: " + ex.Message);
        }

        if (!Registry.TryGet(method, out var action)) return Error(reqId,"Unknown Revit action. Use list_actions.");
        if (action.Kind == "write" && (!WriteGate.Granted || string.IsNullOrWhiteSpace(Str(args,"document_id")) || string.IsNullOrWhiteSpace(Str(args,"operation_id"))))
            return Error(reqId,"Allow Editing and specify document_id and operation_id first.");
        if (method == "edit" && !DirectBatch.Valid(args)) return Error(reqId,"Use explicit dry_run, 1-500 operations, and a separate save step. No Save As overwrite.");

        try
        {
            bool edit = action.Kind == "write";
            object RunOnMainThread(Action started) => MainThread.Run(app =>
            {
                if (!Gate.Valid(credential) || (edit && !WriteGate.Granted)) throw new InvalidOperationException("Direct permission revoked");
                if (edit) EditReceipts.Phase(Str(args,"operation_id"), "validating");
                var rc = new Rc(app) { Started = started };
                if (method is "model_close" or "model_open" or "model_new") {
                    if (!WriteGate.Granted || args.ContainsKey("discard_changes") && args["discard_changes"] is not false) throw new InvalidOperationException("Enable editing first. Discarding unsaved changes is disabled.");
                }
                DocumentTarget.Verify(rc, args, required: edit);   // a wrong model is refused before the edit counts as running
                if(method=="edit" && args["dry_run"] is false){
                    var risk=((List<object>)args["operations"]).Cast<Obj>().Where(o=>System.Text.RegularExpressions.Regex.IsMatch(Str(o,"op"),"delete|purge|remove|print|^save|^workset_|^worksharing|^relinquish",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||o.TryGetValue("overwrite",out var ow)&&ow is not false).ToList();
                    if(risk.Count>0){
                        var dialog=new TaskDialog("Revit Direct D4"){MainInstruction="Apply these changes to "+rc.Doc.Title+"?",MainContent=Json.Write(risk),CommonButtons=TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No,DefaultButton=TaskDialogResult.No};
                        EditReceipts.Phase(Str(args,"operation_id"), "awaiting_approval");
                        if(dialog.Show()!=TaskDialogResult.Yes||!Gate.Valid(credential)||!WriteGate.Granted)throw new InvalidOperationException("Change not approved.");
                        EditReceipts.Phase(Str(args,"operation_id"), "validating");
                    }
                }
                if (action.Kind != "write") started?.Invoke();      // write actions mark it themselves, after their own checks
                return action.Run(rc, args);
            }, QueueTimeout);

            object result = !action.MainThread ? action.Run(null, args)
                : edit ? EditReceipts.Run(method, args, RunOnMainThread) : RunOnMainThread(null);
            var reply = new Obj { ["id"] = reqId, ["ok"] = true, ["result"] = result };
            var unread = UnreadKeys(args);
            if (unread != null) reply["unread"] = unread;   // outside "result": no result shape changes
            try { return Json.Write(reply); }
            catch (Exception ex) when (edit)
            {
                // The receipt would keep the result that cannot be written: every later get_operation_status for
                // this id would fail the same way. Replace it with what the caller is told now.
                string message = "Revit processed the request but could not serialize its result. " + ErrorText(ex);
                EditReceipts.MarkOutcomeUnknown(Str(args, "operation_id"), message);
                return Json.Write(new { id = reqId, ok = true, result = new { state = "outcome_unknown", error = message } });
            }
        }
        catch (Exception ex)
        {
            return Error(reqId, ErrorText(ex));
        }
    }

    /// <summary>
    /// Keys of the request (and of each edit operation) that the handler never asked for. The MCP server reports the
    /// ones its catalogue does not know either as ignoredParams, so a misspelled option is no longer silent.
    /// </summary>
    private static Obj UnreadKeys(Obj args)
    {
        try
        {
            var found = new Obj();
            var top = Unread(args);
            if (top.Count > 0) found["params"] = top;
            if (args.TryGetValue("operations", out var raw) && raw is List<object> ops)
            {
                var byOperation = new Obj();
                for (int i = 0; i < ops.Count; i++)
                    if (ops[i] is Obj op && Unread(op) is List<string> keys && keys.Count > 0)
                        byOperation[(i + 1).ToString(CultureInfo.InvariantCulture)] = keys;
                if (byOperation.Count > 0) found["operations"] = byOperation;
            }
            return found.Count > 0 ? found : null;
        }
        catch { return null; }   // a hint only: never fail a finished request over it
    }

    private static string Error(string id, string message) =>
        Json.Write(new Obj { ["id"] = id, ["ok"] = false, ["error"] = message });
}