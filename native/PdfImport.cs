using System.IO;
using PDFtoImage;
using SkiaSharp;

namespace ZhimoMath;

/// <summary>
/// PDF 导入：用 PDFtoImage（PDFium + SkiaSharp，NuGet 传递依赖）把每页渲染为 PNG，
/// 存到笔记 assets 目录，页面以背景图 + 墨迹层形式批注。
/// 渲染宽度上限 1600px，逐页渲染并报告进度（Total 未知时为 0），避免卡死。
/// 注意：不要改回 WinRT Windows.Data.Pdf——那需要 net8.0-windows10.0.19041.0 TFM，
/// 实测该 TFM 打包的 exe 在用户 Win11 上双击无反应（App 构造未运行），
/// 而 net8.0-windows（与能打开的原型一致）正常。
/// </summary>
public static class PdfImport
{
    public sealed record Result(NoteData Note, int PageCount);

    public static Task<Result> ImportAsync(string pdfPath,
        IProgress<(int Done, int Total)>? progress = null)
        => Task.Run(() => Import(pdfPath, progress));

    private static Result Import(string pdfPath,
        IProgress<(int Done, int Total)>? progress)
    {
        byte[] pdf = File.ReadAllBytes(pdfPath);
        string title = Path.GetFileNameWithoutExtension(pdfPath);
        var note = new NoteData { Title = title, Pages = new List<PageData>() };
        string assets = Store.AssetsDir(note.Id);
        Directory.CreateDirectory(assets);

        int i = 0;
        var options = new RenderOptions(Width: 1600, WithAspectRatio: true);
        try
        {
        foreach (var bitmap in Conversion.ToImages(pdf, options: options))
        {
            using (bitmap)
            {
                // 渲染图宽 1600，逻辑页宽 1120，高度按比例
                double pageW = 1120;
                double pageH = Math.Clamp(
                    1120.0 * bitmap.Height / Math.Max(1, bitmap.Width), 300, 2200);

                string fileName = $"pdf-{i + 1:D4}.png";
                string dest = Path.Combine(assets, fileName);
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100)
                    ?? throw new InvalidOperationException("PDF 页面渲染失败。");
                using (var output = new FileStream(dest, FileMode.Create, FileAccess.Write))
                    data.SaveTo(output);

                note.Pages.Add(new PageData
                {
                    Width = pageW,
                    Height = pageH,
                    Paper = "plain",
                    BackgroundFile = fileName,
                });
            }
            i++;
            progress?.Report((i, 0));
        }
        if (i <= 0) throw new InvalidOperationException("这个 PDF 没有页面。");
        Store.Save(note);
        return new Result(note, i);
        }
        catch
        {
            // 导入失败不留孤儿 assets 目录（没有笔记文件指向它）
            try { Directory.Delete(assets, recursive: true); } catch { /* 忽略 */ }
            throw;
        }
    }
}
