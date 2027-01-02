using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Tesseract;

namespace SahaRehberi;

internal sealed class DungeonOcr : IDisposable
{
    private static readonly object NativeSetup = new();
    private readonly TesseractEngine _engine;

    public DungeonOcr(string appData)
    {
        var folder = Path.Combine(appData, "ocr", "5.2.0");
        lock (NativeSetup)
        {
            Directory.CreateDirectory(folder);
            string native = Directory.CreateDirectory(Path.Combine(folder, "x64")).FullName;
            string data = Directory.CreateDirectory(Path.Combine(folder, "tessdata")).FullName;
            Extract("leptonica-1.82.0.dll", native);
            Extract("tesseract50.dll", native);
            Extract("eng.traineddata", data);
            Extract("LICENSE", folder);
            Extract("NOTICE.txt", folder);
            TesseractEnviornment.CustomSearchPath = folder;
            _engine = new TesseractEngine(data, "eng", EngineMode.LstmOnly);
        }
    }

    public string ReadText(Bitmap frame)
    {
        const int padding = 10;
        double scale = Math.Min(3, 2000d / frame.Width);
        int width = (int)Math.Round(frame.Width * scale);
        int height = (int)Math.Round(frame.Height * scale);
        using var image = new Bitmap(width + padding * 2, height + padding * 2, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using var contrast = new ImageAttributes();
            contrast.SetColorMatrix(new ColorMatrix([
                [-0.525f, -0.525f, -0.525f, 0, 0],
                [-1.03f, -1.03f, -1.03f, 0, 0],
                [-0.195f, -0.195f, -0.195f, 0, 0],
                [0, 0, 0, 1, 0],
                [1.42f, 1.42f, 1.42f, 0, 1]
            ]));
            graphics.DrawImage(frame, new Rectangle(padding, padding, width, height),
                0, 0, frame.Width, frame.Height, GraphicsUnit.Pixel, contrast);
        }

        using var png = new MemoryStream();
        image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        using var pix = Pix.LoadFromMemory(png.ToArray());
        using var page = _engine.Process(pix, PageSegMode.SparseText);
        return page.GetText();
    }

    private static void Extract(string name, string directory)
    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("ocr." + name)
            ?? throw new InvalidDataException("OCR bileşeni bulunamadı.");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        string file = Path.Combine(directory, name);
        if (File.Exists(file))
        {
            using var existing = File.OpenRead(file);
            if (existing.Length == bytes.Length && SHA256.HashData(existing).AsSpan().SequenceEqual(SHA256.HashData(bytes))) return;
        }

        string staged = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(staged, bytes);
            File.Move(staged, file, overwrite: true);
        }
        finally { File.Delete(staged); }
    }

    public void Dispose() => _engine.Dispose();
}
