using System.IO;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ZhimoMath;

/// <summary>
/// PDF 导入：用系统 Windows.Data.Pdf（WinRT，零第三方依赖）把每页渲染为 PNG，
/// 存到笔记 assets 目录，页面以背景图 + 墨迹层形式批注。
/// 渲染宽度上限 1600px，大 PDF 逐页渲染并报告进度，避免卡死。
/// </summary>
public static class PdfImport
{
    public sealed record Result(NoteData Note, int PageCount);

    public static async Task<Result> ImportAsync(string pdfPath,
        IProgress<(int Done, int Total)>? progress = null)
    {
        var file = await StorageFile.GetFileFromPathAsync(pdfPath);
        var doc = await PdfDocument.LoadFromFileAsync(file);
        int count = (int)doc.PageCount;
        if (count <= 0) throw new InvalidOperationException("这个 PDF 没有页面。");

        string title = Path.GetFileNameWithoutExtension(pdfPath);
        var note = new NoteData { Title = title, Pages = new List<PageData>() };
        string assets = Store.AssetsDir(note.Id);
        Directory.CreateDirectory(assets);

        for (int i = 0; i < count; i++)
        {
            using var page = doc.GetPage((uint)i);
            // 页面尺寸（PDF 点，72dpi）缩放到宽 1120 的逻辑页
            double pw = page.Size.Width, ph = page.Size.Height;
            double pageW = 1120;
            double pageH = Math.Clamp(1120 * ph / Math.Max(1, pw), 300, 2200);

            string fileName = $"pdf-{i + 1:D4}.png";
            string dest = Path.Combine(assets, fileName);
            var options = new PdfPageRenderOptions
            {
                DestinationWidth = 1600,
                DestinationHeight = (uint)Math.Max(1, 1600 * ph / Math.Max(1, pw)),
            };
            using (var stream = new InMemoryRandomAccessStream())
            {
                await page.RenderToStreamAsync(stream, options);
                stream.Seek(0);
                using var input = stream.AsStreamForRead();
                using var output = new FileStream(dest, FileMode.Create, FileAccess.Write);
                await input.CopyToAsync(output);
            }

            note.Pages.Add(new PageData
            {
                Width = pageW,
                Height = pageH,
                Paper = "plain",
                BackgroundFile = fileName,
            });
            progress?.Report((i + 1, count));
        }
        Store.Save(note);
        return new Result(note, count);
    }
}
