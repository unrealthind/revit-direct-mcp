using System.Windows.Media.Imaging;
using Autodesk.Revit.UI.Events;
namespace RevitMcpBridge;
internal static class RibbonVisuals
{
    static PushButton status;
    static string last;
    static readonly Dictionary<string,BitmapImage> cache = new();
    static BitmapImage Icon(string name)
    {
        if (cache.TryGetValue(name,out var loaded)) return loaded;
        using var stream=typeof(App).Assembly.GetManifestResourceStream("RevitMcpBridge.Ribbon."+name+".png");
        if(stream==null) throw new InvalidOperationException("Missing ribbon icon: "+name);
        var icon=new BitmapImage(); icon.BeginInit(); icon.CacheOption=BitmapCacheOption.OnLoad;
        icon.StreamSource=stream; icon.EndInit(); icon.Freeze(); cache[name]=icon; return icon;
    }
    internal static void Attach(string name,PushButton button)
    {
        try {
            if(name=="McpStatus") { status=button; Refresh(); }
            else button.LargeImage=Icon(name);
        } catch(Exception ex) { Audit.Write("ribbon_icon",new {name,error=ex.Message}); }
    }
    internal static void Idle(object sender,IdlingEventArgs args) => Refresh();
    internal static void Refresh()
    {
        if(status==null) return;
        var state=BridgeServer.PairState;
        bool enabled=WriteGate.Granted;
        var key=state switch {"paired"=>"paired", "waiting for agent"=>"waiting", "not paired"=>"unpaired", _=>"offline"};
        var id=key+(enabled?"1":"0");
        if(last==id) return;
        last=id;
        try {
            string label=key switch {"paired"=>"Paired", "waiting"=>"Pairing", "unpaired"=>"Unpaired", _=>"Offline"};
            status.ItemText=label+"\nEdits "+(enabled?"ON":"OFF");
            status.ToolTip="MCP Status: "+state+". Editing "+(enabled?"enabled":"disabled")+". Pairing indicates permission, not a continuous connection. Click for details or to restart a stopped bridge.";
            status.LargeImage=Icon(id);
        } catch(Exception ex) { Audit.Write("ribbon_refresh",new {error=ex.Message}); }
    }
}
