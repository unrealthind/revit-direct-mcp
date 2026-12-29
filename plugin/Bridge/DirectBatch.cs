using System.Collections.Generic;
using System;
#if !REVIT2025
using Obj=System.Collections.Generic.Dictionary<string,object>;
#endif
namespace RevitMcpBridge;
internal static class DirectBatch {
 public static bool Valid(Obj p){
  if(!p.TryGetValue("dry_run",out var trial)||trial is not bool||!p.TryGetValue("operations",out var raw)||raw is not List<object> ops||ops.Count is <1 or >500)return false;
  foreach(var item in ops){
   if(item is not Obj op||!op.TryGetValue("op",out var key)||key is not string name||string.IsNullOrWhiteSpace(name))return false;
   if(name.Equals("save",StringComparison.OrdinalIgnoreCase)||name.Equals("save_as",StringComparison.OrdinalIgnoreCase)){
    if(ops.Count!=1||op.TryGetValue("overwrite",out var flag)&&flag is not false)return false;
   }
  }
  return true;
 }
}
