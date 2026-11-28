using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using ScreenShotTG.Models;

namespace ScreenShotTG.Services;

/// <summary>
/// Кодирует снимок в память и подгоняет под лимиты Telegram Bot API:
/// фото — до 10 МБ, ширина+высота ≤ 10000, соотношение сторон ≤ 20:1; документ — до 50 МБ.
/// </summary>
public static class ImageEncoder
{
    private const long PhotoLimit = 9_500_000;      // с запасом от 10 МБ
    private const long DocumentLimit = 49_000_000;  // с запасом от 50 МБ
    private const int MaxDimensionSum = 9_900;      // с запасом от 10000
    private const double MaxRatio = 19.5;

    public static ImagePayload Prepare(Bitmap source, AppSettings settings)
    {
        string? note = null;
        bool asDocument = settings.SendAsDocument;
        var format = settings.ImageFormat;
        int quality = settings.JpegQuality;
        long limit = asDocument ? DocumentLimit : PhotoLimit;

        int w = source.Width, h = source.Height;
        double ratio = (double)Math.Max(w, h) / Math.Min(w, h);

        if (!asDocument && ratio > MaxRatio)
        {
            // Telegram отклонит такое «фото» — отправляем файлом в исходном размере.
            asDocument = true;
            limit = DocumentLimit;
            note = "Необычное соотношение сторон — отправлено как файл.";
        }

        // Для фото уменьшаем, если сумма сторон превышает лимит.
        double scale = 1.0;
        if (!asDocument && w + h > MaxDimensionSum)
        {
            scale = (double)MaxDimensionSum / (w + h);
            note = "Изображение уменьшено под лимиты Telegram для фото (отправьте как файл, чтобы сохранить размер).";
        }

        byte[] data;
        int outW = w, outH = h;
        for (int attempt = 0; ; attempt++)
        {
            Bitmap? scaled = null;
            try
            {
                var bmp = source;
                if (scale < 1.0)
                {
                    outW = Math.Max(1, (int)(w * scale));
                    outH = Math.Max(1, (int)(h * scale));
                    scaled = Resize(source, outW, outH);
                    bmp = scaled;
                }
                data = Encode(bmp, format, quality);
            }
            finally
            {
                scaled?.Dispose();
            }

            if (data.LongLength <= limit)
                break;

            // Слишком большой файл: сначала переходим на JPEG, затем снижаем качество, затем размер.
            if (format == ImageFormatKind.Png)
            {
                format = ImageFormatKind.Jpeg;
                quality = Math.Min(quality, 90);
            }
            else if (quality > 70)
            {
                quality = 70;
            }
            else
            {
                scale *= 0.8;
            }
            note = "Изображение сжато, чтобы уложиться в лимит размера Telegram.";

            if (attempt >= 8)
                throw new InvalidOperationException("Не удалось уменьшить изображение до допустимого размера Telegram.");
        }

        string ext = format == ImageFormatKind.Png ? "png" : "jpg";
        string mime = format == ImageFormatKind.Png ? "image/png" : "image/jpeg";
        var now = DateTime.Now;
        return new ImagePayload(data, $"screenshot_{now:yyyyMMdd_HHmmss}.{ext}", mime, asDocument, outW, outH, now, note);
    }

    private static byte[] Encode(Bitmap bmp, ImageFormatKind format, int quality)
    {
        using var ms = new MemoryStream(1 << 20);
        if (format == ImageFormatKind.Png)
        {
            bmp.Save(ms, ImageFormat.Png);
        }
        else
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var ps = new EncoderParameters(1);
            ps.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
            bmp.Save(ms, codec, ps);
        }
        return ms.ToArray();
    }

    private static Bitmap Resize(Bitmap src, int w, int h)
    {
        var dst = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, 0, 0, w, h);
        return dst;
    }
}
