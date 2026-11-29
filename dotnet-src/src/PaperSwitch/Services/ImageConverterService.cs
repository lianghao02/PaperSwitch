using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PaperSwitch.Services
{
    /// <summary>
    /// 圖片無損封裝與轉 PDF 服務
    /// </summary>
    public class ImageConverterService
    {
        public static ImageConverterService Instance { get; } = new();

        private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff", ".ico"
        };

        public bool IsImageFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var ext = Path.GetExtension(path);
            return SupportedImageExtensions.Contains(ext);
        }

        /// <summary>
        /// 將單一或多個圖片檔案轉換/封裝為單一 PDF
        /// </summary>
        public bool ConvertImagesToPdf(IEnumerable<string> imagePaths, string outputPdfPath)
        {
            var validImages = imagePaths.Where(p => File.Exists(p) && IsImageFile(p)).ToList();
            if (validImages.Count == 0) return false;

            var targetDir = Path.GetDirectoryName(outputPdfPath);
            if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            try
            {
                using var document = new PdfDocument();
                var imageResources = new List<(MemoryStream Stream, XImage Image)>();

                try
                {
                    foreach (var imgPath in validImages)
                    {
                        // 使用 MemoryStream 封裝圖片，避免檔案鎖死
                        byte[] bytes = File.ReadAllBytes(imgPath);
                        using var ms = new MemoryStream(bytes);

                        // 透過 WPF Decoder 取得正確的寬高與方向；多頁 TIFF 逐頁展開，其餘格式取首幀
                        var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        if (decoder.Frames.Count == 0)
                        {
                            return false;
                        }

                        string ext = Path.GetExtension(imgPath);
                        bool isMultiPageTiff = ext.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                                            || ext.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
                                            || decoder is TiffBitmapDecoder;
                        IEnumerable<BitmapFrame> framesToConvert = isMultiPageTiff
                            ? decoder.Frames
                            : new[] { decoder.Frames[0] };

                        foreach (var frame in framesToConvert)
                        {
                            double pixelWidth = frame.PixelWidth;
                            double pixelHeight = frame.PixelHeight;
                            if (pixelWidth <= 0 || pixelHeight <= 0)
                            {
                                return false;
                            }

                            // 依據 96 DPI 換算為 PDF 點數 (Point: 72 points per inch)
                            double dpiX = frame.DpiX > 0 ? frame.DpiX : 96.0;
                            double dpiY = frame.DpiY > 0 ? frame.DpiY : 96.0;

                            double ptWidth = (pixelWidth / dpiX) * 72.0;
                            double ptHeight = (pixelHeight / dpiY) * 72.0;

                            // 先完成 PNG 正規化與 XImage 建立，確定無誤後才 AddPage，避免失敗時產生空白頁或靜默漏頁
                            var pngEncoder = new PngBitmapEncoder();
                            pngEncoder.Frames.Add(frame);
                            using var normalizedPng = new MemoryStream();
                            pngEncoder.Save(normalizedPng);
                            byte[] pngBytes = normalizedPng.ToArray();
                            if (pngBytes.Length == 0)
                            {
                                return false;
                            }

                            // PdfSharp 會在 document.Save 時才讀取影像資料，必須保留來源串流與 XImage 至存檔完成。
                            var normalizedPngRead = new MemoryStream(pngBytes.Length);
                            normalizedPngRead.Write(pngBytes, 0, pngBytes.Length);
                            normalizedPngRead.Position = 0;
                            XImage xImage;
                            try
                            {
                                xImage = XImage.FromStream(normalizedPngRead);
                            }
                            catch
                            {
                                normalizedPngRead.Dispose();
                                throw;
                            }
                            imageResources.Add((normalizedPngRead, xImage));

                            var page = document.AddPage();
                            page.Width = XUnit.FromPoint(ptWidth);
                            page.Height = XUnit.FromPoint(ptHeight);

                            using var gfx = XGraphics.FromPdfPage(page);
                            gfx.DrawImage(xImage, 0, 0, ptWidth, ptHeight);
                        }
                    }

                    if (document.PageCount == 0) return false;

                    document.Save(outputPdfPath);
                    return true;
                }
                finally
                {
                    foreach (var resource in imageResources)
                    {
                        resource.Image.Dispose();
                        resource.Stream.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ImageConverterService] 匯出圖片 PDF 失敗: {ex.Message}");
                return false;
            }
        }
    }
}
