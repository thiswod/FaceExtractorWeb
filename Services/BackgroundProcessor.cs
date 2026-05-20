using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FaceExtractorWeb.Models;

namespace FaceExtractorWeb.Services;

public class BackgroundProcessor : BackgroundService
{
    private readonly JobManager _jobManager;
    private readonly SettingsManager _settingsManager;
    private readonly ILogger<BackgroundProcessor> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly Channel<string> _queue = System.Threading.Channels.Channel.CreateBounded<string>(10);
    private CancellationTokenSource? _currentCts;
    private string? _currentJobId;

    public BackgroundProcessor(JobManager jobManager, SettingsManager settingsManager,
        ILogger<BackgroundProcessor> logger, ILoggerFactory loggerFactory)
    {
        _jobManager = jobManager;
        _settingsManager = settingsManager;
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    public void Enqueue(string jobId)
    {
        _queue.Writer.TryWrite(jobId);
    }

    public void Cancel(string jobId)
    {
        _jobManager.UpdateJob(jobId, j =>
        {
            if (j.Status is "pending")
                j.Status = "cancelled";
        });
        if (jobId == _currentJobId)
            _currentCts?.Cancel();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var jobId in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            var job = _jobManager.GetJob(jobId);
            if (job == null || job.Status == "cancelled")
                continue;

            _currentCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            try
            {
                await ProcessJobAsync(job, _currentCts.Token);
            }
            catch (OperationCanceledException)
            {
                _jobManager.UpdateJob(jobId, j => j.Status = "cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Job {JobId} failed", jobId);
                _jobManager.UpdateJob(jobId, j =>
                {
                    j.Status = "failed";
                    j.ErrorMessage = ex.Message;
                });
            }
            finally
            {
                _currentJobId = null;
                _currentCts?.Dispose();
                _currentCts = null;
            }
        }
    }

    private async Task ProcessJobAsync(ProcessingJob job, CancellationToken ct)
    {
        _currentJobId = job.Id;
        var sw = Stopwatch.StartNew();
        _jobManager.UpdateJob(job.Id, j => j.Status = "processing");

        var outputRoot = _settingsManager.GetSettings().OutputDir;
        Directory.CreateDirectory(outputRoot);
        _jobManager.UpdateJob(job.Id, j => j.LogFilePath = Path.Combine(outputRoot, $"job_{job.Id}.log"));
        _jobManager.AddLog(job.Id, $"开始处理任务，共 {job.VideoPaths.Count} 个视频");

        var totalFaces = 0;

        for (var i = 0; i < job.VideoPaths.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var videoPath = job.VideoPaths[i];
            var videoName = Path.GetFileName(videoPath);
            var videoOutput = Path.Combine(outputRoot,
                Path.GetFileNameWithoutExtension(videoPath) + "_faces");
            var framesDir = Path.Combine(videoOutput, "frames");

            if (Directory.Exists(framesDir))
                Directory.Delete(framesDir, true);
            Directory.CreateDirectory(framesDir);
            Directory.CreateDirectory(videoOutput);

            _jobManager.UpdateJob(job.Id, j =>
            {
                j.CurrentVideo = videoName;
                j.CurrentVideoDetail = $"提取帧...";
            });
            _jobManager.AddLog(job.Id, $"[{i + 1}/{job.VideoPaths.Count}] 提取帧：{videoName}");
            _logger.LogInformation("[{I}/{N}] 提取 {Video}", i + 1, job.VideoPaths.Count, videoName);

            var totalFrames = await ExtractFramesAsync(videoPath, framesDir, ct);
            _jobManager.AddLog(job.Id, $"提取帧完成：{totalFrames} 帧");
            if (totalFrames == 0)
            {
                _jobManager.AddLog(job.Id, $"⚠ {videoName} 未提取到帧，跳过");
                _logger.LogWarning("  ⚠ {Video} 未提取到帧，跳过", videoName);
                _jobManager.UpdateJob(job.Id, j => j.CompletedVideos++);
                continue;
            }

            _jobManager.UpdateJob(job.Id, j =>
            {
                j.CurrentVideoFrames = totalFrames;
                j.CurrentVideoProcessed = 0;
                j.CurrentVideoDetail = $"检测中 0/{totalFrames}";
            });

            var facesFound = await DetectFacesWithProcessAsync(framesDir, videoOutput, videoName, totalFrames, job, ct);

            try { Directory.Delete(framesDir, true); } catch { }

            totalFaces += facesFound;
            _jobManager.AddLog(job.Id, $"{videoName} 完成：发现 {facesFound} 张人脸");
            _jobManager.UpdateJob(job.Id, j =>
            {
                j.CompletedVideos++;
                j.TotalFaces = totalFaces;
            });
        }

        sw.Stop();
        _jobManager.AddLog(job.Id, $"✅ 任务完成：{job.VideoPaths.Count} 个视频，{totalFaces} 张人脸，耗时 {sw.Elapsed.TotalSeconds:F1}s");
        _jobManager.UpdateJob(job.Id, j =>
        {
            j.Status = "completed";
            j.CompletedAt = DateTime.UtcNow;
            j.ElapsedSeconds = sw.Elapsed.TotalSeconds;
        });

        _logger.LogInformation("任务完成: {Videos} 个视频, {Faces} 张人脸, 耗时 {Elapsed}",
            job.VideoPaths.Count, totalFaces, sw.Elapsed);
    }

    private async Task<int> ExtractFramesAsync(string videoPath, string framesDir, CancellationToken ct)
    {
        var outputPattern = Path.Combine(framesDir, "frame_%04d.jpg");

        var tcs = new TaskCompletionSource();
        var stderrLog = new List<string>();
        using (var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = $"-i \"{videoPath}\" -vf fps=1 \"{outputPattern}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            },
            EnableRaisingEvents = true,
        })
        {
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    stderrLog.Add(e.Data);
            };
            process.Exited += (_, _) => tcs.TrySetResult();
            using var reg = ct.Register(() =>
            {
                try { process.Kill(); } catch { }
                tcs.TrySetCanceled();
            });
            process.Start();
            process.BeginErrorReadLine();
            await tcs.Task;
        }

        var frameCount = 0;
        try
        {
            frameCount = Directory.GetFiles(framesDir, "*.jpg").Length;
        }
        catch { }

        _logger.LogInformation("  ffmpeg exit, got {Count} frames. Last stderr lines:", frameCount);
        foreach (var line in stderrLog.TakeLast(10))
            _logger.LogInformation("  ffmpeg: {Line}", line);

        return frameCount;
    }

    // FaceAiSharp/NumSharp 运行在独立子进程中，崩溃不影响主进程
    private async Task<int> DetectFacesWithProcessAsync(string framesDir, string facesDir,
        string videoName, int totalFrames, ProcessingJob job, CancellationToken ct)
    {
        _logger.LogInformation("  DetectFaces (subprocess): {TotalFrames} frames for {Video}", totalFrames, videoName);

        var maxRetries = 3;
        for (var attempt = 0; attempt < maxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            var psi = CreateWorkerProcessStartInfo(framesDir, facesDir);
            using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

            var output = new StringBuilder();
            var error = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data != null) output.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) error.AppendLine(e.Data); };

            var exited = new TaskCompletionSource();
            process.Exited += (_, _) => exited.TrySetResult();
            using var _ = ct.Register(() =>
            {
                try { process.Kill(); } catch { }
                exited.TrySetCanceled();
            });

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            _jobManager.UpdateJob(job.Id, j =>
            {
                j.CurrentVideoDetail = $"检测中 {j.CurrentVideoProcessed}/{totalFrames} (子进程)";
            });

            await exited.Task;

            var resultFile = Path.Combine(facesDir, ".result.json");
            if (process.ExitCode == 0 && File.Exists(resultFile))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(resultFile, ct);
                    var result = System.Text.Json.JsonSerializer.Deserialize<FaceWorkerResult>(json);
                    if (result != null)
                    {
                        _logger.LogInformation("  DetectFaces done: {Faces} faces found in {Video} (attempt {A})",
                            result.FacesFound, videoName, attempt + 1);
                        return result.FacesFound;
                    }
                }
                catch { }
            }

            _logger.LogWarning("  [!] Worker attempt {A}/{MR} failed for {Video} (exit={Exit}). stderr: {Err}",
                attempt + 1, maxRetries, videoName, process.ExitCode, error.ToString().Trim());

            if (attempt < maxRetries - 1)
            {
                _jobManager.AddLog(job.Id, $"⚠ 检测子进程崩溃，正在重试 ({attempt + 2}/{maxRetries})...");
                await Task.Delay(1000 * (attempt + 1), ct);
                // Clean up partial crops before retry
                try { Directory.Delete(facesDir, true); Directory.CreateDirectory(facesDir); } catch { }
            }
        }

        _jobManager.AddLog(job.Id, $"⚠ {videoName}: 检测子进程重试 {maxRetries} 次均失败");
        return 0;
    }

    private static ProcessStartInfo CreateWorkerProcessStartInfo(string framesDir, string facesDir)
    {
        var processPath = Environment.ProcessPath!;
        var dllPath = System.Reflection.Assembly.GetEntryAssembly()?.Location;
        var isDotnet = Path.GetFileNameWithoutExtension(processPath)
            .Equals("dotnet", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        if (isDotnet)
        {
            psi.FileName = processPath;
            psi.ArgumentList.Add(dllPath!);
        }
        else
        {
            psi.FileName = dllPath ?? processPath;
        }

        psi.ArgumentList.Add("--face-worker");
        psi.ArgumentList.Add("--frames-dir");
        psi.ArgumentList.Add(framesDir);
        psi.ArgumentList.Add("--faces-dir");
        psi.ArgumentList.Add(facesDir);
        return psi;
    }

    private record FaceWorkerResult(int FacesFound);
}
