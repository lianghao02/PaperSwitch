using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PaperSwitch.Models
{
    /// <summary>
    /// PDF 縮小容量的三段壓縮強度。
    /// </summary>
    public enum PdfCompressionLevel
    {
        /// <summary>輕度：保留向量文字，僅針對內嵌大圖重新壓縮並最佳化串流。</summary>
        Light = 0,
        /// <summary>中度：掃描件推薦，以約 150 DPI 轉為清晰 JPEG 頁面。</summary>
        Medium = 1,
        /// <summary>高度：體積最小，以約 110 DPI 高壓縮，適合嚴格上傳限制。</summary>
        High = 2
    }

    /// <summary>
    /// PDF 導出與排版設定選項
    /// </summary>
    public partial class ExportOptions : ObservableObject
    {
        [ObservableProperty]
        private bool _mergeIntoSinglePdf = true;

        [ObservableProperty]
        private bool _addPageNumbers = false;

        [ObservableProperty]
        private int _pageNumberPosition = 1;

        [ObservableProperty]
        private double _pageNumberFontSize = 12;

        public double[] PageNumberFontSizes { get; } = [8, 10, 12, 14, 16, 18, 24];

        [ObservableProperty]
        private bool _compressPdf = false;

        [ObservableProperty]
        private PdfCompressionLevel _compressionLevel = PdfCompressionLevel.Light;

        public int CompressionLevelIndex
        {
            get => (int)CompressionLevel;
            set => CompressionLevel = Enum.IsDefined(typeof(PdfCompressionLevel), value)
                ? (PdfCompressionLevel)value
                : PdfCompressionLevel.Light;
        }

        public string CompressionLevelHint => CompressionLevel switch
        {
            PdfCompressionLevel.Light => "保留文字可複製搜尋",
            PdfCompressionLevel.Medium => "文字轉圖片・閱讀列印清晰",
            PdfCompressionLevel.High => "文字轉圖片・極小檔上傳用",
            _ => string.Empty
        };

        partial void OnCompressionLevelChanged(PdfCompressionLevel value)
        {
            OnPropertyChanged(nameof(CompressionLevelIndex));
            OnPropertyChanged(nameof(CompressionLevelHint));
        }

        [ObservableProperty]
        private string _outputDirectory = string.Empty;

        [ObservableProperty]
        private string _customFileName = string.Empty;

        [ObservableProperty]
        private bool _excelFitToPage = true;

        [ObservableProperty]
        private bool _includeFileNameDescription;
    }
}
