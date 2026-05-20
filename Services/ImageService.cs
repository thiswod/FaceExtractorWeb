using FaceExtractorWeb.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Image = SixLabors.ImageSharp.Image;
using Rectangle = SixLabors.ImageSharp.Rectangle;

namespace FaceExtractorWeb.Services;

public class ImageService
{
    private readonly string _inputPath;

    public string OutputPath { get; }

    public ImageService(string inputPath, string outputPath)
    {
        _inputPath = inputPath;
        OutputPath = outputPath;
        Directory.CreateDirectory(OutputPath);
    }

    public List<string> GetInputImages(string? directory = null)
    {
        var dir = directory ?? _inputPath;
        if (!Directory.Exists(dir))
            return [];

        return Directory.GetFiles(dir)
            .Where(file => file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                           file.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                           file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file)
            .ToList();
    }

    public Image<Rgb24> LoadImage(string filePath)
    {
        return Image.Load<Rgb24>(filePath);
    }

    public void SaveFaceCrop(Image<Rgb24> sourceImage, DetectedFace face)
    {
        var cropRect = ClampToImageBounds(face.BoundingBox, sourceImage.Width, sourceImage.Height);
        if (cropRect.Width <= 0 || cropRect.Height <= 0) return;
        using var faceImage = sourceImage.Clone(ctx => ctx.Crop(cropRect));
        var outputPath = Path.Combine(OutputPath, face.GetOutputFileName());
        faceImage.SaveAsJpeg(outputPath);
    }

    private static Rectangle ClampToImageBounds(Rectangle rect, int imageWidth, int imageHeight)
    {
        var x = Math.Max(0, rect.X);
        var y = Math.Max(0, rect.Y);
        var width = Math.Min(rect.Width, imageWidth - x);
        var height = Math.Min(rect.Height, imageHeight - y);
        return new Rectangle(x, y, width, height);
    }
}
