// GGCopy OCR probe — renders a bilingual sample image, runs the real Windows.Media.Ocr engine,
// and prints the recognized lines + the CJK-space-tidy result. Use it to verify the OCR language
// packs on a machine before debugging the app.
//   dotnet run --project windows/tools/OcrProbe -- <output.png>
using System.Drawing;
using System.Drawing.Imaging;

if (args.Length == 0)
{
    Console.WriteLine("usage: OcrProbe <output.png>");
    return;
}

var bmp = new Bitmap(600, 200);
using (var g = Graphics.FromImage(bmp))
{
    g.Clear(Color.White);
    using var font = new Font("Microsoft YaHei", 28);
    g.DrawString("Hello GGCopy OCR 测试 2026", font, Brushes.Black, 20, 60);
}
bmp.Save(args[0], ImageFormat.Png);
bmp.Dispose();
Console.WriteLine("sample image written: " + args[0]);

var languages = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
Console.WriteLine("languages: " + (languages.Count == 0 ? "NONE" : string.Join(", ", languages.Select(l => l.LanguageTag))));

Windows.Media.Ocr.OcrEngine? engine = null;
var zh = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
if (zh != null) engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(zh);
engine ??= Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
if (engine == null)
{
    Console.WriteLine("NO OCR ENGINE (install a language pack: Settings > Time & Language > Language)");
    return;
}

using var fs = File.OpenRead(args[0]);
using var ra = fs.AsRandomAccessStream();
var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ra);
using var software = await decoder.GetSoftwareBitmapAsync();
var result = await engine.RecognizeAsync(software);

Console.WriteLine("raw      : [" + string.Join(" | ", result.Lines.Select(l => l.Text)) + "]");
Console.WriteLine("tidied   : [" + string.Join(" | ", result.Lines.Select(l => Tidy(l.Text))) + "]");

// Same logic as GGCopy.WinForms/OcrEngine.TidyLine
static string Tidy(string line)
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

static bool IsCjk(char c) =>
    (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF) ||
    (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF00 && c <= 0xFFEF);