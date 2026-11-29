using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PaperSwitch.Models;
using PaperSwitch.Services;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace PaperSwitch.Tests
{
    public sealed class PdfCompressionTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"PaperSwitch_Compress_{Guid.NewGuid():N}");

        public PdfCompressionTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private string CreateHeavyPhotoAndTextPdf(string fileName, int width = 2200, int height = 3000)
        {
            string imgPath = Path.Combine(_dir, $"{Path.GetFileNameWithoutExtension(fileName)}.png");
            string pdfPath = Path.Combine(_dir, fileName);

            // 產生帶雜訊與漸層的高解析點陣圖，模擬實務彩色掃描或高畫質照片
            var pixels = new byte[width * height * 3];
            var rng = new Random(20261129);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (y * width + x) * 3;
                    pixels[idx] = (byte)((x * 255 / width + rng.Next(24)) & 0xFF);
                    pixels[idx + 1] = (byte)((y * 255 / height + rng.Next(24)) & 0xFF);
                    pixels[idx + 2] = (byte)(((x + y) * 128 / (width + height) + rng.Next(24)) & 0xFF);
                }
            }

            var bmp = BitmapSource.Create(width, height, 300, 300, PixelFormats.Rgb24, null, pixels, width * 3);
            var pngEncoder = new PngBitmapEncoder();
            pngEncoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = new FileStream(imgPath, FileMode.Create, FileAccess.Write))
            {
                pngEncoder.Save(fs);
            }

            using var doc = new PdfDocument();
            var page = doc.AddPage();
            page.Width = XUnit.FromMillimeter(210);
            page.Height = XUnit.FromMillimeter(297);
            using (var gfx = XGraphics.FromPdfPage(page))
            using (var xImg = XImage.FromFile(imgPath))
            {
                gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
                gfx.DrawString("PAPERSWITCH-VECTOR-TEXT", new XFont("Arial", 16), XBrushes.Black, new XPoint(36, 48));
            }
            doc.Save(pdfPath);
            return pdfPath;
        }

        [Fact]
        public async Task LightCompression_ShrinksEmbeddedImageAndPreservesVectorText()
        {
            string pdfPath = CreateHeavyPhotoAndTextPdf("heavy_light.pdf");
            long beforeBytes = new FileInfo(pdfPath).Length;

            var outcome = await PdfCompressionService.Instance.CompressFileInPlaceAsync(pdfPath, PdfCompressionLevel.Light);

            Assert.True(outcome.Reduced);
            Assert.Equal(beforeBytes, outcome.OriginalBytes);
            Assert.True(outcome.FinalBytes < beforeBytes / 2, $"輕度壓縮應顯著縮小高解析內嵌圖（前={beforeBytes}，後={outcome.FinalBytes}）");
            Assert.Equal(1, PdfService.Instance.GetPageCount(pdfPath));

            // 驗證向量文字串流依然保留在頁面內容中
            using var reopened = PdfReader.Open(pdfPath, PdfDocumentOpenMode.Import);
            byte[] contentBytes = reopened.Pages[0].Contents.Elements.GetDictionary(0)!.Stream.UnfilteredValue;
            string contentText = Encoding.Latin1.GetString(contentBytes);
            Assert.Contains("PAPERSWITCH-VECTOR-TEXT", contentText);
        }

        [Fact]
        public async Task MediumAndHighCompression_ShrinkSignificantlyAndPreserveRotatedDimensions()
        {
            string sourcePdf = CreateHeavyPhotoAndTextPdf("heavy_scan.pdf");
            string mediumPdf = Path.Combine(_dir, "medium.pdf");
            string highPdf = Path.Combine(_dir, "high.pdf");

            var page = PdfImportService.ReadPages(sourcePdf, "掃描件.pdf")[0];
            page.Rotation = 90;

            var opts = new ExportOptions { AddPageNumbers = true };
            Assert.True(PdfService.Instance.ExportArrangedPdf(new[] { page }, mediumPdf, opts));
            Assert.True(PdfService.Instance.ExportArrangedPdf(new[] { page }, highPdf, opts));

            long beforeBytes = new FileInfo(mediumPdf).Length;
            var mediumOutcome = await PdfCompressionService.Instance.CompressFileInPlaceAsync(mediumPdf, PdfCompressionLevel.Medium);
            var highOutcome = await PdfCompressionService.Instance.CompressFileInPlaceAsync(highPdf, PdfCompressionLevel.High);

            Assert.True(mediumOutcome.Reduced);
            Assert.True(highOutcome.Reduced);
            Assert.True(mediumOutcome.FinalBytes < beforeBytes / 4);
            Assert.True(highOutcome.FinalBytes <= mediumOutcome.FinalBytes);

            // 旋轉 90° 的 A4 應保持橫向尺寸（寬 > 高）
            var (w, h, _) = PdfService.Instance.GetPageDimensions(mediumPdf, 0);
            Assert.True(w > h, $"旋轉 90° 後頁面應保持橫向（寬={w}，高={h}）");
            Assert.Equal(1, PdfService.Instance.GetPageCount(mediumPdf));
            Assert.Equal(1, PdfService.Instance.GetPageCount(highPdf));
        }

        [Fact]
        public async Task Compression_NeverInflatesAlreadyMinimalBlankPdf()
        {
            string blankPdf = Path.Combine(_dir, "blank.pdf");
            Assert.True(PdfService.Instance.CreateBlankA4Pdf(blankPdf));
            long beforeBytes = new FileInfo(blankPdf).Length;

            var outcome = await PdfCompressionService.Instance.CompressFileInPlaceAsync(blankPdf, PdfCompressionLevel.High);

            Assert.True(outcome.FinalBytes <= beforeBytes);
            Assert.Equal(outcome.FinalBytes, new FileInfo(blankPdf).Length);
            Assert.Equal(1, PdfService.Instance.GetPageCount(blankPdf));
        }

        [Fact]
        public async Task ExportCoordinator_WithCompressPdfEnabled_ProducesCompressedPdfAndSummary()
        {
            string sourcePdf = CreateHeavyPhotoAndTextPdf("coordinator_heavy.pdf");
            string outDir = Path.Combine(_dir, "out");
            Directory.CreateDirectory(outDir);

            var pages = PdfImportService.ReadPages(sourcePdf, "掃描附件.pdf");
            var options = new ExportOptions
            {
                OutputDirectory = outDir,
                CompressPdf = true,
                CompressionLevel = PdfCompressionLevel.Medium
            };

            var coordinator = new ExportCoordinator();
            var result = await coordinator.ExportAsync(ExportKind.AllPdf, pages, options, default);

            Assert.Empty(result.Errors);
            Assert.Single(result.Files);
            Assert.True(result.FinalTotalBytes < result.OriginalTotalBytes);
            Assert.False(string.IsNullOrWhiteSpace(result.CompressionSummary));
            Assert.Contains("減少", result.CompressionSummary);
        }

        [Fact]
        public void ExportOptions_CompressionLevelHint_MatchesEachStrength()
        {
            var opts = new ExportOptions();
            Assert.False(opts.CompressPdf);
            Assert.Equal(PdfCompressionLevel.Light, opts.CompressionLevel);
            Assert.Contains("保留文字", opts.CompressionLevelHint);

            opts.CompressionLevelIndex = 1;
            Assert.Equal(PdfCompressionLevel.Medium, opts.CompressionLevel);
            Assert.Contains("閱讀列印清晰", opts.CompressionLevelHint);

            opts.CompressionLevelIndex = 2;
            Assert.Equal(PdfCompressionLevel.High, opts.CompressionLevel);
            Assert.Contains("極小檔", opts.CompressionLevelHint);
        }
    }
}
