using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PaperSwitch.Models;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;
using PdfSharpPage = PdfSharp.Pdf.PdfPage;
using WinRtPdfDocument = Windows.Data.Pdf.PdfDocument;

namespace PaperSwitch.Services
{
    /// <summary>
    /// 單次 PDF 壓縮的體積結果。
    /// </summary>
    public sealed record PdfCompressionOutcome(long OriginalBytes, long FinalBytes, bool Reduced)
    {
        public long SavedBytes => Math.Max(0, OriginalBytes - FinalBytes);
    }

    /// <summary>
    /// 零外部相依之 PDF 縮小容量服務：
    /// - 輕度（保留文字）：開啟最佳串流壓縮，安全重壓內嵌 JPEG／無遮罩 RGB 點陣大圖，完整保留向量文字。
    /// - 中度／高度（掃描件強效）：使用 Windows 內建 Windows.Data.Pdf 依指定 DPI 重新封裝為 JPEG 頁面。
    /// 所有模式皆具備「不越壓越大」防呆保護。
    /// </summary>
    public sealed class PdfCompressionService
    {
        public static PdfCompressionService Instance { get; } = new();

        private const int LightMinImageDimension = 256;
        private const int LightMaxImageDimension = 1800;
        private const int LightJpegQuality = 72;
        private const double LightMinSavingsRatio = 0.92;

        private const double MediumTargetDpi = 150.0;
        private const int MediumJpegQuality = 72;
        private const int MediumMaxPixelSide = 2200;

        private const double HighTargetDpi = 110.0;
        private const int HighJpegQuality = 55;
        private const int HighMaxPixelSide = 1600;

        /// <summary>
        /// 依指定強度就地優化已輸出的 PDF（以暫存檔＋不放大保護確保安全）。
        /// </summary>
        public async Task<PdfCompressionOutcome> CompressFileInPlaceAsync(
            string pdfPath,
            PdfCompressionLevel level,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(pdfPath) || !File.Exists(pdfPath))
            {
                return new PdfCompressionOutcome(0, 0, false);
            }

            long originalBytes = new FileInfo(pdfPath).Length;
            if (originalBytes <= 0)
            {
                return new PdfCompressionOutcome(originalBytes, originalBytes, false);
            }

            string candidatePath = pdfPath + "." + Guid.NewGuid().ToString("N") + ".compressed.tmp";
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool produced = level == PdfCompressionLevel.Light
                    ? CompressPreserveText(pdfPath, candidatePath, cancellationToken)
                    : await CompressRasterizedAsync(pdfPath, candidatePath, level, cancellationToken);

                if (!produced || !File.Exists(candidatePath))
                {
                    return new PdfCompressionOutcome(originalBytes, originalBytes, false);
                }

                long compressedBytes = new FileInfo(candidatePath).Length;
                if (compressedBytes > 0 && compressedBytes < originalBytes)
                {
                    File.Move(candidatePath, pdfPath, overwrite: true);
                    return new PdfCompressionOutcome(originalBytes, compressedBytes, true);
                }

                return new PdfCompressionOutcome(originalBytes, originalBytes, false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PdfCompressionService] 壓縮失敗，保留原檔 {pdfPath}: {ex.Message}");
                return new PdfCompressionOutcome(originalBytes, originalBytes, false);
            }
            finally
            {
                try
                {
                    if (File.Exists(candidatePath)) File.Delete(candidatePath);
                }
                catch { }
            }
        }

        /// <summary>
        /// 輕度壓縮：保留向量文字，重壓安全可識別的內嵌大圖並最佳化 PDF 串流。
        /// </summary>
        private static bool CompressPreserveText(string inputPath, string outputPath, CancellationToken cancellationToken)
        {
            using var document = PdfReader.Open(inputPath, PdfDocumentOpenMode.Modify);
            document.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
            document.Options.CompressContentStreams = true;
            document.Options.NoCompression = false;
            document.Options.EnableCcittCompressionForBilevelImages = true;
            document.Options.UseFlateDecoderForJpegImages = PdfUseFlateDecoderForJpegImages.Never;

            var visited = new HashSet<PdfObjectID>();
            foreach (PdfSharpPage page in document.Pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var resources = page.Elements.GetDictionary("/Resources");
                ProcessResourcesDictionary(resources, visited, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            document.Save(outputPath);
            return true;
        }

        private static void ProcessResourcesDictionary(
            PdfDictionary? resources,
            HashSet<PdfObjectID> visited,
            CancellationToken cancellationToken)
        {
            if (resources == null) return;
            var xObjects = resources.Elements.GetDictionary("/XObject");
            if (xObjects == null) return;

            foreach (var key in xObjects.Elements.Keys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = xObjects.Elements[key];
                if (item is PdfReference reference)
                {
                    if (!visited.Add(reference.ObjectID)) continue;
                    item = reference.Value;
                }

                if (item is not PdfDictionary xObject) continue;

                string subtype = xObject.Elements.GetName("/Subtype");
                if (string.Equals(subtype, "/Form", StringComparison.Ordinal))
                {
                    var nestedResources = xObject.Elements.GetDictionary("/Resources");
                    ProcessResourcesDictionary(nestedResources, visited, cancellationToken);
                    continue;
                }

                if (string.Equals(subtype, "/Image", StringComparison.Ordinal))
                {
                    TryRecompressImageXObject(xObject);
                }
            }
        }

        private static void TryRecompressImageXObject(PdfDictionary imageDict)
        {
            if (imageDict.Stream?.Value == null || imageDict.Stream.Value.Length == 0) return;

            // 跳過帶透明遮罩、模板遮罩或自訂色彩解碼轉換（例如掃描件反相 /Decode [1 0]）的影像，避免壓出黑底或反白反黑
            if (imageDict.Elements.ContainsKey("/SMask") ||
                imageDict.Elements.ContainsKey("/Mask") ||
                imageDict.Elements.GetBoolean("/ImageMask") ||
                imageDict.Elements.ContainsKey("/Decode") ||
                imageDict.Elements.ContainsKey("/DecodeParms"))
            {
                return;
            }

            int width = imageDict.Elements.GetInteger("/Width");
            int height = imageDict.Elements.GetInteger("/Height");
            if (width < LightMinImageDimension && height < LightMinImageDimension) return;
            if (width <= 0 || height <= 0) return;

            int bitsPerComponent = imageDict.Elements.ContainsKey("/BitsPerComponent")
                ? imageDict.Elements.GetInteger("/BitsPerComponent")
                : 8;
            if (bitsPerComponent != 8) return;

            string? colorSpace = ResolveSimpleColorSpaceName(imageDict.Elements["/ColorSpace"]);
            if (colorSpace is not ("/DeviceRGB" or "/DeviceGray")) return;

            string? filter = ResolveSingleFilterName(imageDict.Elements["/Filter"]);
            byte[] originalEncoded = imageDict.Stream.Value;

            BitmapSource? decoded = null;
            if (string.Equals(filter, "/DCTDecode", StringComparison.Ordinal))
            {
                decoded = TryDecodeJpeg(originalEncoded);
            }
            else if (filter == null || string.Equals(filter, "/FlateDecode", StringComparison.Ordinal))
            {
                decoded = TryDecodeRawPixelImage(imageDict, width, height, colorSpace);
            }

            if (decoded == null) return;

            byte[]? reencoded = TryEncodeJpeg(decoded, LightMaxImageDimension, LightJpegQuality, out int newWidth, out int newHeight);
            if (reencoded == null || reencoded.Length >= originalEncoded.Length * LightMinSavingsRatio)
            {
                return;
            }

            imageDict.Stream.Value = reencoded;
            imageDict.Elements["/Width"] = new PdfInteger(newWidth);
            imageDict.Elements["/Height"] = new PdfInteger(newHeight);
            imageDict.Elements["/BitsPerComponent"] = new PdfInteger(8);
            imageDict.Elements["/ColorSpace"] = new PdfName("/DeviceRGB");
            imageDict.Elements["/Filter"] = new PdfName("/DCTDecode");
            imageDict.Elements["/Length"] = new PdfInteger(reencoded.Length);
            imageDict.Elements.Remove("/DecodeParms");
            imageDict.Elements.Remove("/Decode");
        }

        private static string? ResolveSimpleColorSpaceName(PdfItem? item)
        {
            if (item is PdfReference reference) item = reference.Value;
            if (item is PdfName name) return name.Value;
            if (item is PdfArray { Elements.Count: 1 } arr && arr.Elements[0] is PdfName arrName)
            {
                return arrName.Value;
            }
            return null;
        }

        private static string? ResolveSingleFilterName(PdfItem? item)
        {
            if (item == null) return null;
            if (item is PdfReference reference) item = reference.Value;
            if (item is PdfName name) return name.Value;
            if (item is PdfArray arr)
            {
                if (arr.Elements.Count == 0) return null;
                if (arr.Elements.Count == 1 && arr.Elements[0] is PdfName onlyFilter) return onlyFilter.Value;
                return "/UnsupportedChain";
            }
            return "/Unsupported";
        }

        private static BitmapSource? TryDecodeJpeg(byte[] jpegBytes)
        {
            try
            {
                using var ms = new MemoryStream(jpegBytes, writable: false);
                var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0) return null;
                var frame = decoder.Frames[0];
                frame.Freeze();
                return frame;
            }
            catch
            {
                return null;
            }
        }

        private static BitmapSource? TryDecodeRawPixelImage(PdfDictionary imageDict, int width, int height, string colorSpace)
        {
            try
            {
                byte[] raw = imageDict.Stream.UnfilteredValue;
                int channels = colorSpace == "/DeviceRGB" ? 3 : 1;
                int stride = width * channels;
                long expected = (long)stride * height;
                if (raw == null || raw.Length != expected) return null;

                var pixelFormat = channels == 3 ? PixelFormats.Rgb24 : PixelFormats.Gray8;
                var bitmap = BitmapSource.Create(width, height, 96, 96, pixelFormat, null, raw, stride);
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        private static byte[]? TryEncodeJpeg(
            BitmapSource source,
            int maxDimension,
            int quality,
            out int encodedWidth,
            out int encodedHeight)
        {
            encodedWidth = source.PixelWidth;
            encodedHeight = source.PixelHeight;

            try
            {
                BitmapSource target = source;
                int longest = Math.Max(source.PixelWidth, source.PixelHeight);
                if (longest > maxDimension)
                {
                    double scale = (double)maxDimension / longest;
                    var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                    scaled.Freeze();
                    target = scaled;
                    encodedWidth = target.PixelWidth;
                    encodedHeight = target.PixelHeight;
                }

                // 統一轉成 Bgr24，確保 JpegBitmapEncoder 輸出標準 3 通道 /DeviceRGB JPEG
                if (target.Format != PixelFormats.Bgr24)
                {
                    var converted = new FormatConvertedBitmap(target, PixelFormats.Bgr24, null, 0);
                    converted.Freeze();
                    target = converted;
                }

                var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 30, 95) };
                encoder.Frames.Add(BitmapFrame.Create(target));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                return ms.ToArray();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 中度／高度壓縮：以 Windows 內建 PDF 渲染器將每頁依指定 DPI 重新繪製為 JPEG 頁面。
        /// 保留原始閱讀方向之實體頁面尺寸（點數），同時自動保留頁碼與旋轉成果。
        /// </summary>
        private static async Task<bool> CompressRasterizedAsync(
            string inputPath,
            string outputPath,
            PdfCompressionLevel level,
            CancellationToken cancellationToken)
        {
            double targetDpi = level == PdfCompressionLevel.High ? HighTargetDpi : MediumTargetDpi;
            int jpegQuality = level == PdfCompressionLevel.High ? HighJpegQuality : MediumJpegQuality;
            int maxPixelSide = level == PdfCompressionLevel.High ? HighMaxPixelSide : MediumMaxPixelSide;

            var storageFile = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(inputPath));
            var winRtDoc = await WinRtPdfDocument.LoadFromFileAsync(storageFile);
            int pageCount = (int)winRtDoc.PageCount;
            if (pageCount == 0) return false;

            using var outDoc = new PdfSharpDocument();
            outDoc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
            outDoc.Options.CompressContentStreams = true;
            outDoc.Options.UseFlateDecoderForJpegImages = PdfUseFlateDecoderForJpegImages.Never;

            var imageResources = new List<(MemoryStream Stream, XImage Image)>(pageCount);
            try
            {
                for (int i = 0; i < pageCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    double widthPt;
                    double heightPt;
                    byte[] jpegBytes;
                    using (var winRtPage = winRtDoc.GetPage((uint)i))
                    using (var renderStream = new InMemoryRandomAccessStream())
                    {
                        // WinRT PdfPage.Size 已包含旋轉與裁切後的實際視覺尺寸（96 DPI DIP）
                        widthPt = Math.Max(1.0, winRtPage.Size.Width * 72.0 / 96.0);
                        heightPt = Math.Max(1.0, winRtPage.Size.Height * 72.0 / 96.0);

                        double rawW = Math.Max(160.0, widthPt * targetDpi / 72.0);
                        double rawH = Math.Max(160.0, heightPt * targetDpi / 72.0);
                        double longest = Math.Max(rawW, rawH);
                        if (longest > maxPixelSide)
                        {
                            double ratio = maxPixelSide / longest;
                            rawW *= ratio;
                            rawH *= ratio;
                        }

                        uint destW = (uint)Math.Max(1, Math.Round(rawW));
                        uint destH = (uint)Math.Max(1, Math.Round(rawH));

                        var renderOptions = new PdfPageRenderOptions
                        {
                            DestinationWidth = destW,
                            DestinationHeight = destH,
                            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255)
                        };
                        await winRtPage.RenderToStreamAsync(renderStream, renderOptions);
                        renderStream.Seek(0);
                        using var netStream = renderStream.AsStreamForRead();
                        var decoder = BitmapDecoder.Create(netStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        var frame = decoder.Frames[0];
                        BitmapSource rgb = frame.Format == PixelFormats.Bgr24
                            ? frame
                            : new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0);
                        rgb.Freeze();

                        var encoder = new JpegBitmapEncoder { QualityLevel = jpegQuality };
                        encoder.Frames.Add(BitmapFrame.Create(rgb));
                        using var jpegOut = new MemoryStream();
                        encoder.Save(jpegOut);
                        jpegBytes = jpegOut.ToArray();
                    }

                    var page = outDoc.AddPage();
                    page.Width = XUnit.FromPoint(widthPt);
                    page.Height = XUnit.FromPoint(heightPt);

                    var jpegReadStream = new MemoryStream(jpegBytes.Length);
                    jpegReadStream.Write(jpegBytes, 0, jpegBytes.Length);
                    jpegReadStream.Position = 0;
                    var xImage = XImage.FromStream(jpegReadStream);
                    imageResources.Add((jpegReadStream, xImage));

                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(xImage, 0, 0, widthPt, heightPt);
                }

                cancellationToken.ThrowIfCancellationRequested();
                outDoc.Save(outputPath);
                return true;
            }
            finally
            {
                foreach (var (stream, xImg) in imageResources)
                {
                    try { xImg.Dispose(); } catch { }
                    try { stream.Dispose(); } catch { }
                }
            }
        }

        public static string FormatFileSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            double kb = bytes / 1024.0;
            if (kb < 1024.0) return $"{kb.ToString("0.#", CultureInfo.InvariantCulture)} KB";
            double mb = kb / 1024.0;
            return $"{mb.ToString("0.##", CultureInfo.InvariantCulture)} MB";
        }

        public static string BuildCompressionNote(long originalBytes, long finalBytes)
        {
            if (originalBytes <= 0) return string.Empty;
            if (finalBytes < originalBytes)
            {
                double savedPercent = (originalBytes - finalBytes) * 100.0 / originalBytes;
                return $"容量變化：{FormatFileSize(originalBytes)} → {FormatFileSize(finalBytes)}（減少 {savedPercent.ToString("0.#", CultureInfo.InvariantCulture)}%）";
            }

            return $"容量變化：原檔已精簡（{FormatFileSize(originalBytes)}），維持原容量未放大";
        }
    }
}
