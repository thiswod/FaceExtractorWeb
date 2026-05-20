using System.Collections.Concurrent;
using FaceExtractorWeb.Models;

namespace FaceExtractorWeb.Services;

public class JobManager
{
    private readonly ConcurrentDictionary<string, ProcessingJob> _jobs = new();

    public ProcessingJob CreateJob(List<string> files, string outputDir)
    {
        var job = new ProcessingJob
        {
            VideoPaths = files,
            TotalVideos = files.Count,
            OutputDir = outputDir,
            Status = "pending",
        };
        _jobs[job.Id] = job;
        return job;
    }

    public ProcessingJob? GetJob(string id)
    {
        _jobs.TryGetValue(id, out var job);
        return job;
    }

    public List<ProcessingJob> GetAllJobs()
    {
        return _jobs.Values
            .OrderByDescending(j => j.CreatedAt)
            .ToList();
    }

    public void UpdateJob(string id, Action<ProcessingJob> update)
    {
        if (_jobs.TryGetValue(id, out var job))
        {
            lock (job)
            {
                update(job);
            }
        }
    }

    public void CancelJob(string id)
    {
        UpdateJob(id, j =>
        {
            if (j.Status is "pending" or "processing")
                j.Status = "cancelled";
        });
    }

    public void AddLog(string id, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        UpdateJob(id, j =>
        {
            j.RecentLogs.Add(line);
            if (j.RecentLogs.Count > 200)
                j.RecentLogs.RemoveRange(0, j.RecentLogs.Count - 200);
        });
        var job = GetJob(id);
        if (job?.LogFilePath != null)
        {
            try { File.AppendAllText(job.LogFilePath, line + Environment.NewLine); }
            catch { /* best effort */ }
        }
    }
}
