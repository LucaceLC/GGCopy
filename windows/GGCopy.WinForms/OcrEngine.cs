using System.Drawing;
using System.Drawing.Imaging;
using GGCopy.Core;

namespace GGCopy;

/// <summary>
/// Offline text recognition using Windows.Media.Ocr (WinRT). No network, ships with Windows 10/11.
/// Prefers Simplified Chinese, then English, then the user's profile languages.
/// </summary>
internal static class OcrEngine
{
    public static bool IsAvailable
    {
        get
        {
            try
            {
                _ = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Remove engine-inserted spaces between CJK characters (keeps Latin word spacing).</summary>
    public static string TidyLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return line;
        var chars = line.ToCharArray();
        for (var i = 1; i < chars.Length - 1; i++)
        {
            if (chars[i] != ' ') continue;
            if (IsCjk(chars[i - 1]) && IsCjk(chars[i + 1])) chars[i] = '\u0000';
        }
        return new string(chars.Where(c => c != '\u0000').ToArray());
    }

    private static bool IsCjk(char c) =>
        (c >= 0x4E00 && c <= 0x9FFF) ||   // CJK Unified Ideographs
        (c >= 0x3400 && c <= 0x4DBF) ||   // Extension A
        (c >= 0x3000 && c <= 0x303F) ||   // CJK punctuation
        (c >= 0xFF00 && c <= 0xFFEF);     // Fullwidth forms

    public static string DescribeLanguages()
    {
        try
        {
            var langs = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
            return langs.Count == 0 ? "无" : string.Join(", ", langs.Select(l => l.LanguageTag));
        }
        catch { return "不可用"; }
    }

    public static async Task<string> RecognizeAsync(Bitmap bitmap)
    {
        var languages = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
        Windows.Media.Ocr.OcrEngine? engine = null;
        var zh = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
        if (zh != null) engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(zh);
        if (engine == null)
        {
            var en = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
            if (en != null) engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(en);
        }
        engine ??= Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) throw new InvalidOperationException("系统未安装 OCR 语言包（设置 → 时间和语言 → 语言 → 添加中文/英文）");

        using var ms = new MemoryStream();
        bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        ms.Position = 0;
        using var raStream = ms.AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(raStream);
        using var software = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(software);
        // Lines are returned top-to-bottom by the engine; join with newlines.
        // Windows OCR inserts a space between every CJK glyph; drop those so Chinese reads naturally,
        // while keeping real word boundaries in Latin text.
        return string.Join("\n", result.Lines.Select(l => TidyLine(l.Text)));
    }
}