using System.IO;
using System.Text;
using System.Windows.Media.Imaging;

namespace ZhimoMath;

/// <summary>
/// 最小 PDF 生成器：每页一张 JPEG（DCTDecode）全幅图片，无第三方依赖。
/// 页面尺寸按图片像素等比映射到 A4 长边（横版 842x595pt / 竖版 595x842pt）。
/// </summary>
public static class PdfExport
{
    public static void Write(string path, IReadOnlyList<BitmapSource> pages)
    {
        if (pages.Count == 0) throw new InvalidOperationException("没有可导出的页面");

        // 先把每页编码为 JPEG
        var jpegs = new List<(byte[] Data, int W, int H)>();
        foreach (var page in pages)
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(page));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            jpegs.Add((ms.ToArray(), page.PixelWidth, page.PixelHeight));
        }

        // 对象编号规划：
        // 1 = Catalog, 2 = Pages, 每页 i: Page=3+i*3, Content=4+i*3, Image=5+i*3
        int objectCount = 2 + jpegs.Count * 3;
        var offsets = new long[objectCount + 1];

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        void WriteAscii(string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s);
            fs.Write(bytes, 0, bytes.Length);
        }
        void BeginObj(int num)
        {
            offsets[num] = fs.Position;
            WriteAscii($"{num} 0 obj\n");
        }

        WriteAscii("%PDF-1.4\n%");
        fs.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }, 0, 5);

        BeginObj(1);
        WriteAscii("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        var kids = string.Join(" ", Enumerable.Range(0, jpegs.Count).Select(i => $"{3 + i * 3} 0 R"));
        BeginObj(2);
        WriteAscii($"<< /Type /Pages /Kids [{kids}] /Count {jpegs.Count} >>\nendobj\n");

        for (int i = 0; i < jpegs.Count; i++)
        {
            var (data, pw, ph) = jpegs[i];
            bool landscape = pw >= ph;
            double pageW = landscape ? 842 : 595;
            double pageH = landscape ? 595 : 842;
            int pageObj = 3 + i * 3, contentObj = 4 + i * 3, imageObj = 5 + i * 3;

            BeginObj(pageObj);
            WriteAscii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pageW:0} {pageH:0}] " +
                       $"/Resources << /XObject << /Im{i} {imageObj} 0 R >> >> " +
                       $"/Contents {contentObj} 0 R >>\nendobj\n");

            string content = $"q {pageW:0.##} 0 0 {pageH:0.##} 0 0 cm /Im{i} Do Q\n";
            BeginObj(contentObj);
            WriteAscii($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n");
            WriteAscii(content);
            WriteAscii("endstream\nendobj\n");

            BeginObj(imageObj);
            WriteAscii($"<< /Type /XObject /Subtype /Image /Width {pw} /Height {ph} " +
                       $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode " +
                       $"/Length {data.Length} >>\nstream\n");
            fs.Write(data, 0, data.Length);
            WriteAscii("\nendstream\nendobj\n");
        }

        long xrefPos = fs.Position;
        WriteAscii($"xref\n0 {objectCount + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int n = 1; n <= objectCount; n++)
            WriteAscii($"{offsets[n]:D10} 00000 n \n");
        WriteAscii($"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\n" +
                   $"startxref\n{xrefPos}\n%%EOF\n");
    }
}
