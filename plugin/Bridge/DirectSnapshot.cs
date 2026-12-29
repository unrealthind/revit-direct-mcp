namespace RevitMcpBridge;

internal static class DirectSnapshot
{
    public static object Capture(Rc rc, Obj p)
    {
        DocumentTarget.Verify(rc,p,true);
        var doc = rc.UiDoc.Document;
        var view = rc.UiDoc.ActiveView;
        if (p.ContainsKey("view_id")) {
            if (!long.TryParse(NeedStr(p,"view_id"), NumberStyles.None, CultureInfo.InvariantCulture, out long id) || id <= 0)
                throw new ArgumentException("Use a positive view ID as text.");
            view = doc.GetElement(new ElementId(id)) as View;
        }
        if (view == null || view.IsTemplate || !view.CanBePrinted)
            throw new ArgumentException("Choose a printable view or sheet.");
        if (p.Keys.Any(k => k != "document_id" && k != "view_id" && k != "width_px"))
            throw new ArgumentException("Only document_id, view_id and width_px are supported.");
        int width = Int(p,"width_px",2000,512,4096);
        var folder = IOPath.Combine(IOPath.GetTempPath(), "RevitDirect-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            using var opt = new ImageExportOptions {
                FilePath=IOPath.Combine(folder,"view"), ExportRange=ExportRange.SetOfViews,
                ZoomType=ZoomFitType.FitToPage, FitDirection=FitDirectionType.Horizontal,
                PixelSize=width, HLRandWFViewsFileType=ImageFileType.PNG,
                ShadowViewsFileType=ImageFileType.PNG, ImageResolution=ImageResolution.DPI_150
            };
            opt.SetViewsAndSheets(new List<ElementId>{view.Id});
            doc.ExportImage(opt);
            var file = new FileInfo(Directory.GetFiles(folder,"*.png").Single());
            if (file.Length < 33 || file.Length > 16*1024*1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Invalid or oversized PNG. Try a smaller width.");
            var bytes = File.ReadAllBytes(file.FullName);
            return new {documentId=DocumentTarget.SessionId(doc), viewId=view.Id.Value.ToString(CultureInfo.InvariantCulture),
                viewName=view.Name, viewType=view.ViewType.ToString(), scale=view.Scale, unsaved=doc.IsModified,
                capturedUtc=DateTime.UtcNow.ToString("O"), png=Convert.ToBase64String(bytes)};
        } finally {
            foreach(var f in Directory.GetFiles(folder,"*.png")) File.Delete(f);
            Directory.Delete(folder,false);
        }
    }
}
