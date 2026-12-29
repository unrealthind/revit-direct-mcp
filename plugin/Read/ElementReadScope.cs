namespace RevitMcpBridge;

/// <summary>Shared host-view and explicit-reference scope for element reads and counts.</summary>
internal sealed class ElementReadScope
{
    private readonly Document host;
    private readonly LinkScope link;
    private readonly View view;
    private readonly List<string> missing = new();
    private readonly List<string> excluded = new();

    // Null means no reference filter; an empty selection must never widen to a full collection.
    public IEnumerable<Element> References { get; }

    public ElementReadScope(Document host, Obj p, LinkScope link)
    {
        this.host = host;
        this.link = link;
        // Has treats explicit null as absent. Never silently drop a supplied selector.
        bool named = p.ContainsKey("view"), numbered = p.ContainsKey("view_id");
        if (named && numbered) throw new ArgumentException("Give either view or view_id, not both.");
        if (numbered)
        {
            view = host.GetElement(NeedId(p, "view_id")) as View;
            if (view == null || view.IsTemplate) throw new ArgumentException("view_id must identify a non-template host view.");
        }
        else if (named)
        {
            if (p["view"] is string name && !string.IsNullOrWhiteSpace(name))
                view = Find.ViewOf(host, NeedRef(p, "view"));
            else
            {
                view = host.GetElement(NeedId(p, "view")) as View;
                if (view == null || view.IsTemplate) throw new ArgumentException("view must identify a non-template host view.");
            }
        }
        if (view != null && !FilteredElementCollector.IsViewValidForElementIteration(host, view.Id))
            throw new ArgumentException($"View '{view.Name}' does not support element collection.");

        bool ids = p.ContainsKey("ids"), unique = p.ContainsKey("unique_ids");
        if (!ids && !unique) return;
        if (ids && unique) throw new ArgumentException("Give either ids or unique_ids.");
        var doc = link?.Doc ?? host;
        string where = link == null ? "this model" : $"link '{doc.Title}'";
        bool allowMissing = Flag(p, "allow_missing", false);
        var found = new List<Element>();
        References = found;
        // Use the same view collector as category queries, including the specific link instance.
        var visible = view == null ? null : new HashSet<long>(Collect().WhereElementIsNotElementType().ToElementIds().Select(id => id.Value));
        void Add(Element e, string key)
        {
            if (e == null)
            {
                if (!allowMissing) throw new ArgumentException($"No element with id '{key}' in {where}.");
                missing.Add(key);
            }
            else if (visible != null && !visible.Contains(e.Id.Value)) excluded.Add(key);
            else found.Add(e);
        }

        if (ids)
            foreach (var id in Ids(p, "ids").Distinct()) Add(doc.GetElement(id), Text(id.Value));
        else
            foreach (string id in StrList(p, "unique_ids", 5000).Distinct()) Add(doc.GetElement(id), id);
    }

    public FilteredElementCollector Collect() => view == null ? new FilteredElementCollector(link?.Doc ?? host)
        : link == null ? new FilteredElementCollector(host, view.Id)
        : new FilteredElementCollector(host, view.Id, link.Instance.Id);

    public void Describe(Obj result)
    {
        result["viewScoped"] = view != null;
        if (view != null)
        {
            result["viewId"] = view.Id.Value;
            result["viewName"] = view.Name;
            if (References != null) result["excludedByViewIds"] = excluded;
        }
        if (References != null) result["missingIds"] = missing;
    }
}
