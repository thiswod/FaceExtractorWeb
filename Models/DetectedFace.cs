using Rectangle = SixLabors.ImageSharp.Rectangle;

namespace FaceExtractorWeb.Models;

public class DetectedFace
{
    public Rectangle BoundingBox { get; }
    public float Confidence { get; }
    public string SourceFileName { get; }
    public int FaceIndex { get; }

    public DetectedFace(Rectangle boundingBox, float confidence, string sourceFileName, int faceIndex)
    {
        BoundingBox = boundingBox;
        Confidence = confidence;
        SourceFileName = sourceFileName;
        FaceIndex = faceIndex;
    }

    public string GetOutputFileName()
    {
        var baseName = Path.GetFileNameWithoutExtension(SourceFileName);
        return $"{baseName}_face_{FaceIndex:D3}_{Confidence:F2}.jpg";
    }
}
