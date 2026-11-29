using System.IO;

namespace CSDViewer.Ocr;

internal static class OcrSearchSettings
{
    public const string Languages = "eng+jpn";
    public const string VerticalJapaneseModel = "jpn_vert";
    public const string EngineMode = "1";
    public const string PageSegmentationMode = "12";
    public const string TesseractOpenMpThreadLimit = "1";
    public const int MaxTesseractProcesses = 4;
    public const int RasterDpi = 400;
    public const int LineRemovalInkThreshold = 127;
    public const double LineRemovalReferenceDpi = 400;
    public const int LineRemovalMaxGlyphSize = 160;
    public const int LineRemovalLongLineLength = 151;
    public const double LineRemovalMarginRatio = 0.08;

    public static readonly string BundledTesseractDirectory = Path.Combine(AppContext.BaseDirectory, "Tesseract-OCR");
}
