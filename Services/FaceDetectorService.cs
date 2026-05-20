using FaceAiSharp;
using FaceExtractorWeb.Models;
using Microsoft.ML.OnnxRuntime;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Rectangle = SixLabors.ImageSharp.Rectangle;

namespace FaceExtractorWeb.Services;

public class FaceDetectorService : IDisposable
{
    private readonly IFaceDetectorWithLandmarks _detector;
    private readonly ILogger<FaceDetectorService> _logger;
    private bool _disposed;

    public FaceDetectorService(ILogger<FaceDetectorService> logger)
    {
        _logger = logger;
        using var sessionOptions = new Microsoft.ML.OnnxRuntime.SessionOptions();
        sessionOptions.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
        _detector = FaceAiSharpBundleFactory.CreateFaceDetectorWithLandmarks(sessionOptions);
    }

    public List<DetectedFace> DetectFaces(Image<Rgb24> image, string sourceFileName)
    {
        var rawFaces = _detector.DetectFaces(image);
        var detectedFaces = new List<DetectedFace>();
        var faceIndex = 0;

        foreach (var rawFace in rawFaces)
        {
            if (rawFace.Confidence.HasValue && rawFace.Confidence.Value < AppSettings.MinConfidence)
                continue;

            var boundingBox = Rectangle.Round(rawFace.Box);
            var detectedFace = new DetectedFace(
                boundingBox: boundingBox,
                confidence: rawFace.Confidence.GetValueOrDefault(1.0f),
                sourceFileName: sourceFileName,
                faceIndex: faceIndex);

            detectedFaces.Add(detectedFace);
            faceIndex++;
        }

        // log diagnostics if detector returned results but nothing passed threshold
        if (rawFaces.Count > 0 && detectedFaces.Count == 0)
        {
            var confidences = rawFaces.Select(f => f.Confidence?.ToString("F4") ?? "null");
            _logger.LogWarning("  [{File}] Detector found {Raw} faces but all below threshold {Threshold}. Confidences: {Cs}",
                sourceFileName, rawFaces.Count, AppSettings.MinConfidence, string.Join(", ", confidences));
        }
        else if (rawFaces.Count == 0)
        {
            _logger.LogInformation("  [{File}] Detector found 0 faces", sourceFileName);
        }

        return detectedFaces;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_detector is IDisposable disposable)
            disposable.Dispose();
        _disposed = true;
    }
}
