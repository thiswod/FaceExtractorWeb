using System.Diagnostics;
using System.IO.Compression;
using FaceExtractorWeb.Models;
using FaceExtractorWeb.Services;
using Serilog;

// ── 子进程工作模式（崩溃隔离）─────────────────────
if (args.Length > 0 && args[0] == "--face-worker")
    return await FaceDetectionWorker.Run(args);

// ── 诊断：检查 ONNX Runtime 原生库 ────────────────
try
{
    var nativeName = OperatingSystem.IsWindows() ? "onnxruntime.dll" : "libonnxruntime.so";
    var ortPath = Path.Combine(AppContext.BaseDirectory, nativeName);
    Console.WriteLine($"[Diag] BaseDir: {AppContext.BaseDirectory}");
    Console.WriteLine($"[Diag] {nativeName} exists: {File.Exists(ortPath)}");
    if (File.Exists(ortPath))
    {
        var verInfo = FileVersionInfo.GetVersionInfo(ortPath);
        Console.WriteLine($"[Diag] {nativeName} version: {verInfo.FileVersion}");
    }
    // Try to create a minimal session to verify native library works
    using var testOpts = new Microsoft.ML.OnnxRuntime.SessionOptions();
    Console.WriteLine("[Diag] SessionOptions created OK");
}
catch (Exception ex)
{
    Console.WriteLine($"[Diag] ONNX Runtime init FAILED: {ex.GetType().FullName}: {ex.Message}");
    if (ex.InnerException != null)
        Console.WriteLine($"[Diag] Inner: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}");
}

var logDir = Path.Combine(AppContext.BaseDirectory, "logs");
Directory.CreateDirectory(logDir);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("FaceExtractorWeb", Serilog.Events.LogEventLevel.Information)
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(Path.Combine(logDir, "app-.log"),
        rollingInterval: RollingInterval.Day,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();

builder.Services.AddSingleton<JobManager>();
builder.Services.AddSingleton(new SettingsManager(Directory.GetCurrentDirectory()));
builder.Services.AddSingleton<BackgroundProcessor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<BackgroundProcessor>());

builder.WebHost.UseUrls(builder.Configuration.GetValue<string>("Urls") ?? "http://0.0.0.0:8080");
builder.WebHost.UseContentRoot(AppContext.BaseDirectory);

var app = builder.Build();

app.UseStaticFiles();

// ── 设置 ──────────────────────────────────────────

app.MapGet("/api/settings", (SettingsManager sm) => sm.GetSettings());

app.MapPost("/api/settings", (SettingsDto dto, SettingsManager sm) =>
{
    sm.UpdateSettings(dto);
    return sm.GetSettings();
});

// ── 文件浏览 ──────────────────────────────────────

app.MapGet("/api/files", (string? path) =>
{
    var currentPath = path ?? "/";
    if (!Directory.Exists(currentPath))
        return Results.NotFound(new { error = "目录不存在" });

    var dirInfo = new DirectoryInfo(currentPath);
    var parentPath = dirInfo.Parent?.FullName;

    var directories = Directory.GetDirectories(currentPath)
        .Select(d => new DirectoryInfo(d).Name)
        .OrderBy(n => n)
        .ToList();

    var files = Directory.GetFiles(currentPath)
        .Select(f => new FileInfo(f))
        .Where(f => AppSettings.SupportedExtensions.Contains(f.Extension))
        .Select(f => new
        {
            name = f.Name,
            size = f.Length,
            lastModified = f.LastWriteTimeUtc.ToString("o"),
        })
        .OrderBy(f => f.name)
        .ToList();

    return Results.Ok(new
    {
        currentPath = dirInfo.FullName,
        parentPath,
        directories,
        files,
    });
});

// ── 任务管理 ──────────────────────────────────────

app.MapPost("/api/jobs", async (CreateJobRequest req, JobManager jm, BackgroundProcessor bp) =>
{
    if (req.Files == null || req.Files.Count == 0)
        return Results.BadRequest(new { error = "请选择至少一个视频文件" });

    if (string.IsNullOrWhiteSpace(req.OutputDir))
        return Results.BadRequest(new { error = "请设置输出目录" });

    var missing = req.Files.FirstOrDefault(f => !File.Exists(f));
    if (missing != null)
        return Results.BadRequest(new { error = $"文件不存在: {missing}" });

    var job = jm.CreateJob(req.Files, req.OutputDir);
    bp.Enqueue(job.Id);
    return Results.Ok(job);
});

app.MapGet("/api/jobs", (JobManager jm) =>
{
    var jobs = jm.GetAllJobs();
    return Results.Ok(jobs.Select(j => new
    {
        j.Id,
        j.Status,
        j.TotalVideos,
        j.CompletedVideos,
        j.CurrentVideo,
        j.CurrentVideoDetail,
        j.TotalFaces,
        j.ErrorMessage,
        j.CreatedAt,
        j.CompletedAt,
        j.ElapsedSeconds,
    }));
});

app.MapGet("/api/jobs/{id}", (string id, int? sinceLogs, JobManager jm) =>
{
    var job = jm.GetJob(id);
    if (job == null)
        return Results.NotFound();

    var logs = sinceLogs.HasValue
        ? (sinceLogs.Value < job.RecentLogs.Count ? job.RecentLogs.Skip(sinceLogs.Value).ToList() : [])
        : job.RecentLogs;

    return Results.Ok(new
    {
        job.Id,
        job.Status,
        job.TotalVideos,
        job.CompletedVideos,
        job.CurrentVideo,
        job.CurrentVideoFrames,
        job.CurrentVideoProcessed,
        job.CurrentVideoDetail,
        job.TotalFaces,
        job.ErrorMessage,
        RecentLogs = logs,
        LogCount = job.RecentLogs.Count,
        job.CreatedAt,
        job.CompletedAt,
        job.ElapsedSeconds,
    });
});

app.MapGet("/api/jobs/{id}/download", (string id, JobManager jm) =>
{
    var job = jm.GetJob(id);
    if (job == null)
        return Results.NotFound();

    if (job.Status != "completed")
        return Results.BadRequest(new { error = "任务未完成" });

    var outputRoot = job.OutputDir;
    if (string.IsNullOrEmpty(outputRoot) || !Directory.Exists(outputRoot))
        return Results.NotFound(new { error = "输出目录不存在" });

    var zipPath = Path.Combine(Path.GetTempPath(), $"faces_{id}.zip");
    if (File.Exists(zipPath))
        File.Delete(zipPath);

    ZipFile.CreateFromDirectory(outputRoot, zipPath);
    var stream = new DeleteOnCloseStream(zipPath);
    return Results.File(stream, "application/zip", $"faces_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
});

app.MapGet("/api/jobs/{id}/log", (string id, JobManager jm) =>
{
    var job = jm.GetJob(id);
    if (job?.LogFilePath == null || !File.Exists(job.LogFilePath))
        return Results.NotFound(new { error = "日志文件不存在" });

    var text = File.ReadAllText(job.LogFilePath);
    return Results.Ok(new { log = text });
});

app.MapGet("/api/jobs/{id}/log/download", (string id, JobManager jm) =>
{
    var job = jm.GetJob(id);
    if (job?.LogFilePath == null || !File.Exists(job.LogFilePath))
        return Results.NotFound(new { error = "日志文件不存在" });

    var stream = new FileStream(job.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    return Results.File(stream, "text/plain", $"job_{id}.log");
});

app.MapDelete("/api/jobs/{id}", (string id, JobManager jm, BackgroundProcessor bp) =>
{
    jm.CancelJob(id);
    bp.Cancel(id);
    return Results.Ok();
});

app.MapFallbackToFile("index.html");

await app.RunAsync();

return 0;

// ── 请求 DTO ──────────────────────────────────────

record CreateJobRequest(List<string>? Files, string? OutputDir);

// ── 下载完成后自动删除临时 zip ────────────────────
file sealed class DeleteOnCloseStream : FileStream
{
    private readonly string _path;
    public DeleteOnCloseStream(string path) : base(path, FileMode.Open, FileAccess.Read, FileShare.Delete)
    {
        _path = path;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_path); } catch { }
    }
}
