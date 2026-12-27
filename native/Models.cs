using System.IO;
using System.Text.Json;
using System.Windows.Ink;

namespace ZhimoMath;

/// <summary>一页上的文本框 / 图片元素（笔迹单独存 ISF）。</summary>
public sealed class ElementData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "text";          // text | image
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 320;
    public double H { get; set; } = 80;
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 28;
    public string Color { get; set; } = "#1C2436";
    public string ImageBase64 { get; set; } = "";       // PNG base64
    public ElementData Clone() => (ElementData)MemberwiseClone();
}

public sealed class PageData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public double Width { get; set; } = 1120;
    public double Height { get; set; } = 760;
    public string Paper { get; set; } = "grid";         // plain | ruled | grid | dots
    public string StrokesIsf { get; set; } = "";        // StrokeCollection ISF 的 base64
    public List<ElementData> Elements { get; set; } = new();

    public PageData Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Width = Width,
        Height = Height,
        Paper = Paper,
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
    public List<PageData> Pages { get; set; } = new() { new PageData() };
}

/// <summary>笔记库列表项（不含页面内容）。</summary>
public sealed class NoteMeta
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public long Updated { get; set; }
    public int Pages { get; set; }
    public string UpdatedText =>
        DateTimeOffset.FromUnixTimeMilliseconds(Updated).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
    public string PagesText => $"{Pages} 页";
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
                    result.Add(new NoteMeta
                    {
                        Id = note.Id,
                        Title = note.Title,
                        Updated = note.Updated,
                        Pages = note.Pages.Count,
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
            return JsonSerializer.Deserialize<NoteData>(File.ReadAllText(path), JsonOpts);
        }
        catch { return null; }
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
    }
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
