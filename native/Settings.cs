using System.IO;
using System.Text.Json;

namespace ZhimoMath;

/// <summary>
/// 应用设置（持久化到 %LocalAppData%\ZhimoMath\settings.json，
/// 数据目录沿用旧名 ZhimoMath，避免改名丢笔记）。
/// 字段与设置页一一对应，全部真实生效，不放假开关。
/// </summary>
public sealed class AppSettings
{
    // 绘图
    public bool FingerDraw { get; set; }                 // 用手指绘图（关=手指不落墨，防误触）
    public bool Pressure { get; set; } = true;           // 压感（钢笔）
    public bool Correction { get; set; } = true;         // 停顿修正
    // PDF
    public string PdfLayout { get; set; } = "分页显示";  // 分页显示 | 连续显示
    public bool InvertPdf { get; set; }                  // 反转 PDF 颜色
    // 工具栏
    public int ToolbarColorCount { get; set; } = 3;      // 常驻常用色个数 3|5|8
    public string ToolbarPosition { get; set; } = "底部"; // 顶部 | 底部
    public string ShapePanelSide { get; set; } = "右边";  // 图形面板 左边 | 右边
    public bool LaserEnabled { get; set; } = true;       // 激光笔工具开关
    // 手势
    public bool LongPressPaste { get; set; } = true;     // 长按粘贴
    // 工具状态记忆
    public string PenKind { get; set; } = "ball";        // ball | fountain
    public string PenColor { get; set; } = "#1C2436";
    public double PenThickness { get; set; } = 3;
    public string MarkerColor { get; set; } = "#FFDB30";
    public double MarkerThickness { get; set; } = 4;
    public double MarkerOpacity { get; set; } = 0.55;
    public bool EraserByStroke { get; set; } = true;
    public double EraserSize { get; set; } = 30;
    public string LassoMode { get; set; } = "free";      // free | rect
    // 笔记库文件夹（空文件夹也要显示，单独持久化）
    public List<string> Folders { get; set; } = new() { "我的讲义" };

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ZhimoMath", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(SettingsPath), JsonOpts);
                if (s != null)
                {
                    s.Folders = (s.Folders ?? new List<string>())
                        .Where(f => !string.IsNullOrWhiteSpace(f))
                        .Select(f => f.Trim()).Distinct().ToList();
                    if (s.Folders.Count == 0) s.Folders.Add("我的讲义");
                    if (s.ToolbarColorCount is not (3 or 5 or 8)) s.ToolbarColorCount = 3;
                    if (s.PenKind is not ("ball" or "fountain")) s.PenKind = "ball";
                    if (s.LassoMode is not ("free" or "rect")) s.LassoMode = "free";
                    if (s.PdfLayout is not ("分页显示" or "连续显示")) s.PdfLayout = "分页显示";
                    if (s.ToolbarPosition is not ("顶部" or "底部")) s.ToolbarPosition = "底部";
                    if (s.ShapePanelSide is not ("左边" or "右边")) s.ShapePanelSide = "右边";
                    s.PenColor ??= "#1C2436";
                    s.MarkerColor ??= "#FFDB30";
                    s.PenThickness = Math.Clamp(s.PenThickness, 1, 8);
                    s.MarkerThickness = Math.Clamp(s.MarkerThickness, 2, 8);
                    s.MarkerOpacity = Math.Clamp(s.MarkerOpacity, 0.1, 1);
                    s.EraserSize = Math.Clamp(s.EraserSize, 8, 120);
                    return s;
                }
            }
        }
        catch { /* 设置损坏时用默认值，不阻断启动 */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch { /* 设置保存失败不打扰使用 */ }
    }
}
