using System.Text.Json;
using FaceExtractorWeb.Models;

namespace FaceExtractorWeb.Services;

public static class FaceDetectionWorker
{
    public static async Task<int> Run(string[] args)
    {
        var framesDir = GetArg(args, "--frames-dir");
        var facesDir = GetArg(args, "--faces-dir");

        if (framesDir == null || facesDir == null)
        {
            await Console.Error.WriteLineAsync("Usage: --face-worker --frames-dir <path> --faces-dir <path>");
            return 1;
        }

        Directory.CreateDirectory(facesDir);
        var svc = new ImageService(framesDir, facesDir);
        var frameFiles = svc.GetInputImages(framesDir);

        if (frameFiles.Count == 0)
        {
            await File.WriteAllTextAsync(
                Path.Combine(facesDir, ".result.json"),
                """{"facesFound":0}""");
            return 0;
        }

        using var detector = new FaceDetectorService(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FaceDetectorService>.Instance);

        var totalFaces = 0;
        foreach (var framePath in frameFiles)
        {
            try
            {
                using var image = svc.LoadImage(framePath);
                var faces = detector.DetectFaces(image, Path.GetFileName(framePath));
                foreach (var face in faces)
                    svc.SaveFaceCrop(image, face);
                totalFaces += faces.Count;
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"Error: {Path.GetFileName(framePath)}: {ex.Message}");
            }
        }

        var result = new { facesFound = totalFaces };
        await File.WriteAllTextAsync(
            Path.Combine(facesDir, ".result.json"),
            JsonSerializer.Serialize(result));

        return 0;
    }

    private static string? GetArg(string[] args, string key)
    {
        var idx = Array.IndexOf(args, key);
        return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
    }
}
