using System.IO;
using System.Text.Json;
using System.Windows.Ink;

namespace ZhimoMath;

/// <summary>一页上的文本框 / 图片元素（笔迹单独存 ISF）。</summary>
public sealed class ElementData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "text";          // text | image | tape | graph
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 320;
    public double H { get; set; } = 80;
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 28;
    public string Color { get; set; } = "#1C2436";
    public string ImageBase64 { get; set; } = "";       // PNG base64
    public double Rotation { get; set; }                 // 元素旋转角（度）
    public bool TapeHidden { get; set; } = true;         // 胶带：true=遮住，false=揭开
    public string Expr { get; set; } = "";               // 函数图像表达式
    public double XMin { get; set; } = -6;
    public double XMax { get; set; } = 6;
    public double YMin { get; set; } = -4;
    public double YMax { get; set; } = 4;
    public bool ShowRoots { get; set; } = true;
    public string ShapeKind { get; set; } = "";          // kind=shape 时的图形种类
    public string FillColor { get; set; } = "";          // 填充色，空=不填充
    public double StrokeWidth { get; set; } = 3;         // 图形描边粗细
    public ElementData Clone() => (ElementData)MemberwiseClone();
}

public sealed class PageData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Width { get; set; } = 1120;
    public double Height { get; set; } = 760;
    public string Paper { get; set; } = "grid";         // plain | ruled | grid | dots
    public string BgColor { get; set; } = "#FFFFFF";     // 页面背景色
    public double Spacing { get; set; } = 40;            // 纸纹间距
    public string BackgroundFile { get; set; } = "";    // PDF 页图文件名（相对 assets 目录），空=无背景
    public string StrokesIsf { get; set; } = "";        // StrokeCollection ISF 的 base64
    public List<ElementData> Elements { get; set; } = new();

    public PageData Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Width = Width,
        Height = Height,
        Paper = Paper,
        BgColor = BgColor,
        Spacing = Spacing,
        BackgroundFile = BackgroundFile,
        StrokesIsf = StrokesIsf,
        Elements = Elements.Select(e => e.Clone()).ToList(),
    };
}

public sealed class NoteData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "未命名笔记";
    public long Created { get; set; } = DateTimeOffset.Now.ToUnixTimeMilliseconds();
    public long Updated { get; set; } = DateTimeOffset.Now.ToUnixTimeMilliseconds();
    public int CurrentPage { get; set; }
    public string Folder { get; set; } = "我的讲义";
    public bool Favorite { get; set; }
    public bool Trashed { get; set; }
    public string CoverBase64 { get; set; } = "";        // 笔记库封面缩略图 JPEG base64
    public List<PageData> Pages { get; set; } = new() { new PageData() };
}

/// <summary>笔记库列表项（不含页面内容）。</summary>
public sealed class NoteMeta
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public long Updated { get; set; }
    public int Pages { get; set; }
    public string Folder { get; set; } = "我的讲义";
    public bool Favorite { get; set; }
    public bool Trashed { get; set; }
    public string CoverBase64 { get; set; } = "";
    public string FavoriteMark => Favorite ? "★" : "☆";
    public string UpdatedText =>
        DateTimeOffset.FromUnixTimeMilliseconds(Updated).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
    public string PagesText => $"{Pages} 页";
    public string MetaText => $"{Folder} · {Pages} 页 · {UpdatedText}";
}

/// <summary>本地存储：%LocalAppData%\ZhimoMath\notes\{id}.json</summary>
public static class Store
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "ZhimoMath", "notes");

    private static string PathOf(string id) => Path.Combine(DataDir, id + ".json");

    public static List<NoteMeta> ListMetas()
    {
        var result = new List<NoteMeta>();
        try
        {
            Directory.CreateDirectory(DataDir);
            foreach (var file in Directory.GetFiles(DataDir, "*.json"))
            {
                try
                {
                    var note = JsonSerializer.Deserialize<NoteData>(File.ReadAllText(file), JsonOpts);
                    if (note == null) continue;
                    Sanitize(note);
                    result.Add(new NoteMeta
                    {
                        Id = note.Id,
                        Title = note.Title,
                        Updated = note.Updated,
                        Pages = note.Pages.Count,
                        Folder = string.IsNullOrWhiteSpace(note.Folder) ? "我的讲义" : note.Folder,
                        Favorite = note.Favorite,
                        Trashed = note.Trashed,
                        CoverBase64 = note.CoverBase64,
                    });
                }
                catch { /* 单个文件损坏不影响列表 */ }
            }
        }
        catch { /* 目录不可用时返回空列表 */ }
        return result.OrderByDescending(m => m.Updated).ToList();
    }

    public static NoteData? Load(string id)
    {
        try
        {
            var path = PathOf(id);
            if (!File.Exists(path)) return null;
            var note = JsonSerializer.Deserialize<NoteData>(File.ReadAllText(path), JsonOpts);
            return note == null ? null : Sanitize(note);
        }
        catch { return null; }
    }

    /// <summary>旧版/损坏 JSON 可能带 null 集合或非法尺寸，读入时统一兜底防崩。</summary>
    private static NoteData Sanitize(NoteData note)
    {
        note.Title ??= "未命名笔记";
        if (string.IsNullOrWhiteSpace(note.Folder)) note.Folder = "我的讲义";
        note.CoverBase64 ??= "";
        note.Pages ??= new List<PageData>();
        if (note.Pages.Count == 0) note.Pages.Add(new PageData());
        foreach (var page in note.Pages)
        {
            if (!(page.Width > 0) || !double.IsFinite(page.Width)) page.Width = 1120;
            if (!(page.Height > 0) || !double.IsFinite(page.Height)) page.Height = 760;
            page.Paper ??= "grid";
            page.BgColor ??= "#FFFFFF";
            if (!(page.Spacing > 0)) page.Spacing = 40;
            page.BackgroundFile ??= "";
            page.StrokesIsf ??= "";
            page.Elements ??= new List<ElementData>();
            foreach (var el in page.Elements)
            {
                el.Kind ??= "text";
                el.Text ??= "";
                el.Color ??= "#1C2436";
                el.ImageBase64 ??= "";
                el.Expr ??= "";
                el.ShapeKind ??= "";
                el.FillColor ??= "";
                if (!(el.W > 0) || !double.IsFinite(el.W)) el.W = 320;
                if (!(el.H > 0) || !double.IsFinite(el.H)) el.H = 80;
                if (!double.IsFinite(el.X)) el.X = 0;
                if (!double.IsFinite(el.Y)) el.Y = 0;
                if (!double.IsFinite(el.Rotation)) el.Rotation = 0;
                el.FontSize = Math.Clamp(el.FontSize, 8, 120);
                el.StrokeWidth = Math.Clamp(el.StrokeWidth, 0.5, 32);
            }
        }
        note.CurrentPage = Math.Clamp(note.CurrentPage, 0, note.Pages.Count - 1);
        return note;
    }

    public static void Save(NoteData note)
    {
        Directory.CreateDirectory(DataDir);
        note.Updated = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        var path = PathOf(note.Id);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(note, JsonOpts));
        File.Move(tmp, path, overwrite: true);
    }

    public static void Delete(string id)
    {
        try { File.Delete(PathOf(id)); } catch { /* 忽略 */ }
        try
        {
            string dir = AssetsDir(id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>PDF 页图等大文件存这里：notes\{id}-assets\</summary>
    public static string AssetsDir(string noteId) =>
        Path.Combine(DataDir, noteId + "-assets");

    public static string AssetPath(string noteId, string fileName) =>
        Path.Combine(AssetsDir(noteId), fileName);
}

/// <summary>StrokeCollection 与 ISF base64 互转。</summary>
public static class InkCodec
{
    public static string ToBase64(StrokeCollection strokes)
    {
        if (strokes.Count == 0) return "";
        using var ms = new MemoryStream();
        strokes.Save(ms);
        return Convert.ToBase64String(ms.ToArray());
    }

    public static StrokeCollection FromBase64(string base64)
    {
        if (string.IsNullOrEmpty(base64)) return new StrokeCollection();
        try
        {
            using var ms = new MemoryStream(Convert.FromBase64String(base64));
            return new StrokeCollection(ms);
        }
        catch { return new StrokeCollection(); }
    }
}
