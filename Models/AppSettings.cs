namespace FaceExtractorWeb.Models;

public static class AppSettings
{
    public const double MinConfidence = 0.5;
    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".avi", ".mov", ".mkv", ".wmv", ".flv"
    };
}
