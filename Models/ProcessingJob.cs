namespace FaceExtractorWeb.Models;

public class ProcessingJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Status { get; set; } = "pending";
    public List<string> VideoPaths { get; set; } = [];
    public int TotalVideos { get; set; }
    public int CompletedVideos { get; set; }
    public string? CurrentVideo { get; set; }
    public int CurrentVideoFrames { get; set; }
    public int CurrentVideoProcessed { get; set; }
    public string? CurrentVideoDetail { get; set; }
    public int TotalFaces { get; set; }
    public string? OutputDir { get; set; }
    public string? ErrorMessage { get; set; }
    public List<string> RecentLogs { get; set; } = [];
    public string? LogFilePath { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string? ZipPath { get; set; }
    public double ElapsedSeconds { get; set; }
}
