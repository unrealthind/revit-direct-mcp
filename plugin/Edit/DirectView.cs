namespace RevitMcpBridge;
internal static class DirectView {
 public static void Register(Dictionary<string,Func<EditContext,Obj,object>> ops)=>ops.Add("category_visibility",Run);
 static object Run(EditContext c,Obj p){
  var v=c.UiDoc.ActiveView;
  if(NeedStr(p,"view_id")!=v.Id.Value.ToString(CultureInfo.InvariantCulture)||v.IsTemplate||v.ViewTemplateId!=ElementId.InvalidElementId||v.GetPrimaryViewId()!=ElementId.InvalidElementId||v.GetDependentViewIds().Count>0||v.IsTemporaryViewPropertiesModeEnabled()||v.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate))throw new ArgumentException("Activate the specified independent view without template or temporary overrides.");
  var name=NeedStr(p,"category");var cat=c.Doc.Settings.Categories.get_Item(name);
  if(cat==null||!v.CanCategoryBeHidden(cat.Id))throw new ArgumentException("Category not hideable.");
  if(!p.TryGetValue("hidden",out var value)||value is not bool hidden)throw new ArgumentException("Boolean hidden required.");
  Bool(p,"hidden");var before=v.GetCategoryHidden(cat.Id);if(before!=hidden)v.SetCategoryHidden(cat.Id,hidden);
  if(v.GetCategoryHidden(cat.Id)!=hidden)throw new InvalidOperationException("Visibility mismatch");
  return new {view=v.Name,category=name,before,hidden};
 }
}
