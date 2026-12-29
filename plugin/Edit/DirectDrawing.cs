namespace RevitMcpBridge;

internal static class DirectDrawing
{
    public static void Register(Dictionary<string, Func<EditContext, Obj, object>> ops)
        => ops.Add("solid_polygon_create", SolidPolygon);

    // boundary: ordered [x,y] corners in batch units. Model XY in plans;
    // otherwise offsets along view right/up, as in tag_edit.
    private static object SolidPolygon(EditContext c, Obj p)
    {
        var doc = c.Doc;
        var view = Find.ViewOrActive(doc, p);
        if (!Has(p, "color")) throw new ArgumentException("Give a solid fill 'color'.");
        var color = DocOps.ColorOf(p["color"], "color");
        var loop = EditContext.Loop(NeedArr(p, "boundary", 5000), "boundary", 0);
        if (view is not ViewPlan)
        {
            var frame = Transform.Identity;
            frame.Origin = view.Origin;
            frame.BasisX = view.RightDirection;
            frame.BasisY = view.UpDirection;
            frame.BasisZ = frame.BasisX.CrossProduct(frame.BasisY);
            loop = CurveLoop.CreateViaTransform(loop, frame);
        }

        string rgb = $"{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
        var type = SolidType(doc, color, rgb);
        // FilledRegion.Create defaults to Thin Lines, independent of localized style names.
        var region = FilledRegion.Create(doc, type.Id, view.Id, new List<CurveLoop> { loop });
        return new { id = region.Id.Value, view = view.Name, view_id = view.Id.Value,
            type = type.Name, type_id = type.Id.Value, color = "#" + rgb };
    }

    private static FilledRegionType SolidType(Document doc, Color color, string rgb)
    {
        var solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement))
            .Cast<FillPatternElement>().FirstOrDefault(f =>
            {
                using var pattern = f.GetFillPattern();
                return pattern.Target == FillPatternTarget.Drafting && pattern.IsSolidFill;
            }) ?? throw new InvalidOperationException("No solid drafting fill pattern in this project.");
        var types = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType))
            .Cast<FilledRegionType>().ToList();
        var seed = types.FirstOrDefault() ?? throw new InvalidOperationException("No filled region type in this project.");
        foreach (var candidate in types)
        {
            if (candidate.ForegroundPatternId != solid.Id || !candidate.IsMasking || candidate.LineWeight != 1 ||
                candidate.BackgroundPatternId != ElementId.InvalidElementId) continue;
            var value = candidate.ForegroundPatternColor;
            if (value.IsValid && value.Red == color.Red && value.Green == color.Green && value.Blue == color.Blue)
                return candidate;
        }

        // Never recolor an existing type, even if its name matches.
        var names = new HashSet<string>(types.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
        string stem = "Solid RGB " + rgb, name = stem;
        for (int i = 2; names.Contains(name); i++) name = $"{stem} ({i})";
        var type = (FilledRegionType)seed.Duplicate(name);
        type.IsMasking = true;
        type.BackgroundPatternId = ElementId.InvalidElementId;
        type.ForegroundPatternId = solid.Id;
        type.ForegroundPatternColor = color;
        type.LineWeight = 1;
        return type;
    }
}
