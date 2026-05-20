// ─── 状态 ────────────────────────────────────────
let currentPath = '/';
let selectedFiles = new Map(); // path -> { name, size }
let currentFileList = []; // current directory file list (for select all)
let _lastDirData = null; // last directory data for re-render
let _lastClickIndex = -1; // last clicked file index for shift-select
let pollTimers = new Map(); // jobId -> interval
let _logCounters = new Map(); // jobId -> last known log count
let _logCache = new Map(); // jobId -> accumulated log lines
let settingsCache = null;

// ─── 启动 ─────────────────────────────────────────
document.addEventListener('DOMContentLoaded', async () => {
    await loadSettings();
    const savedPath = localStorage.getItem('currentPath') || '/';
    await browsePath(savedPath);
    loadJobs();
    setInterval(loadJobs, 3000);
});

// ─── 设置 ─────────────────────────────────────────
async function loadSettings() {
    try {
        const res = await fetch('/api/settings');
        settingsCache = await res.json();
        document.getElementById('inputOutputDir').value = settingsCache.outputDir || '';
    } catch { }
}

document.getElementById('btnSaveSettings').addEventListener('click', async () => {
    const outputDir = document.getElementById('inputOutputDir').value.trim();
    if (!outputDir) return alert('请输入输出目录');

    try {
        const res = await fetch('/api/settings', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ outputDir }),
        });
        settingsCache = await res.json();
        bootstrap.Modal.getInstance(document.getElementById('settingsModal')).hide();
    } catch (e) {
        alert('保存失败: ' + e.message);
    }
});

// ─── 文件浏览 ─────────────────────────────────────
document.getElementById('btnGoUp').addEventListener('click', () => {
    const parent = document.getElementById('btnGoUp').dataset.parent;
    if (parent) browsePath(parent);
});

document.getElementById('btnSelectAll').addEventListener('click', () => {
    const allSelected = currentFileList.every(f => selectedFiles.has(f.path));
    for (const f of currentFileList) {
        if (allSelected)
            selectedFiles.delete(f.path);
        else
            selectedFiles.set(f.path, { name: f.name, size: f.size });
    }
    document.getElementById('btnSelectAll').textContent = allSelected ? '全选' : '取消全选';
    updateSelectionUI();
    renderFileListWithData(); // refresh checkboxes without reloading
});

async function browsePath(path) {
    currentPath = path;
    _lastClickIndex = -1;
    document.getElementById('fileList').innerHTML =
        '<div class="loading"><div class="spinner"></div> 加载中...</div>';

    try {
        const res = await fetch('/api/files?path=' + encodeURIComponent(path));
        if (!res.ok) throw new Error('加载失败');
        const data = await res.json();

        document.getElementById('lblCurrentPath').textContent = data.currentPath;
        document.getElementById('btnGoUp').dataset.parent = data.parentPath || '';
        document.getElementById('btnGoUp').style.display = data.parentPath ? '' : 'none';
        document.getElementById('lblFileCount').textContent =
            data.files.length + ' 个视频';

        localStorage.setItem('currentPath', data.currentPath);
        renderBreadcrumb(data.currentPath);
        renderFileList(data);
    } catch {
        document.getElementById('fileList').innerHTML =
            '<div class="text-center text-danger py-4">加载失败</div>';
    }
}

function renderBreadcrumb(currentPath) {
    const parts = currentPath.split(/[\\/]/).filter(Boolean);
    let html = '';
    let acc = '';
    html += `<li class="breadcrumb-item"><a onclick="browsePath('/')">/</a></li>`;
    for (const p of parts) {
        acc += '/' + p;
        const onclickAcc = escapeOnclick(acc);
        html += `<li class="breadcrumb-item"><a onclick="browsePath('${onclickAcc}')">${escapeAttr(p)}</a></li>`;
    }
    document.getElementById('breadcrumb').innerHTML = html;
}

function escapeAttr(s) {
    return s.replace(/&/g, '&amp;').replace(/'/g, '&#39;').replace(/"/g, '&quot;').replace(/\\/g, '&#92;');
}
function escapeOnclick(s) {
    return s.replace(/\\/g, '\\\\').replace(/'/g, "\\'");
}

function renderFileList(data) {
    _lastDirData = data;
    currentFileList = data.files.map(f => ({
        path: (data.currentPath + '/' + f.name).replace(/\/+/g, '/'),
        name: f.name,
        size: f.size,
    }));
    document.getElementById('btnSelectAll').textContent = '全选';
    renderFileListWithData();
}

function renderFileListWithData() {
    const container = document.getElementById('fileList');
    let html = '';

    if (_lastDirData) {
        for (const dir of _lastDirData.directories) {
            const dirPath = escapeOnclick((_lastDirData.currentPath + '/' + dir).replace(/\/+/g, '/'));
            html += `
                <div class="file-item" onclick="browsePath('${dirPath}')">
                    <span class="file-icon">&#128193;</span>
                    <span class="file-name">${escapeAttr(dir)}/</span>
                    <span class="file-size">目录</span>
                </div>`;
        }
    }

    for (let i = 0; i < currentFileList.length; i++) {
        const f = currentFileList[i];
        const checked = selectedFiles.has(f.path) ? 'checked' : '';
        const size = formatSize(f.size);
        const onclickPath = escapeOnclick(f.path);
        const onclickName = escapeOnclick(f.name);
        html += `
            <div class="file-item ${checked ? 'selected' : ''}"
                onclick="toggleFile(${i}, '${onclickPath}', '${onclickName}', ${f.size}, event)">
                <span class="file-icon">&#127916;</span>
                <span class="file-name">${escapeAttr(f.name)}</span>
                <span class="file-size">${size}</span>
                <input type="checkbox" class="file-check" ${checked}>
            </div>`;
    }

    if (!currentFileList.length && _lastDirData && !_lastDirData.directories.length) {
        html = '<div class="text-center text-muted py-4">此目录中没有视频文件</div>';
    }

    container.innerHTML = html;
}

// ─── 文件选择 ─────────────────────────────────────
function toggleFile(index, path, name, size, event) {
    const shift = event && event.shiftKey;
    const ctrl = event && event.ctrlKey || event && event.metaKey;

    if (shift && _lastClickIndex >= 0 && _lastClickIndex < currentFileList.length) {
        // Shift+Click: 如果点击的文件已选中则取消范围，否则选中范围（追加，不清空）
        const start = Math.min(_lastClickIndex, index);
        const end = Math.max(_lastClickIndex, index);
        const deselect = selectedFiles.has(path);
        for (let i = start; i <= end; i++) {
            const f = currentFileList[i];
            if (deselect)
                selectedFiles.delete(f.path);
            else
                selectedFiles.set(f.path, { name: f.name, size: f.size });
        }
    } else {
        // 普通 Click / Ctrl+Click: 切换当前文件，不影响其他选中
        if (selectedFiles.has(path))
            selectedFiles.delete(path);
        else
            selectedFiles.set(path, { name, size });
        _lastClickIndex = index;
    }

    updateSelectionUI();
    renderFileListWithData();
}

document.getElementById('btnClearSelected').addEventListener('click', () => {
    selectedFiles.clear();
    _lastClickIndex = -1;
    updateSelectionUI();
    renderFileListWithData();
});

function updateSelectionUI() {
    const count = selectedFiles.size;
    document.getElementById('lblSelectedCount').textContent = count;
    document.getElementById('btnStart').disabled = count === 0;
    document.getElementById('btnClearSelected').style.display = count > 0 ? '' : 'none';

    // sync select-all button state
    const allSelected = currentFileList.length > 0 && currentFileList.every(f => selectedFiles.has(f.path));
    document.getElementById('btnSelectAll').textContent = allSelected ? '取消全选' : '全选';

    const container = document.getElementById('selectedList');
    if (count === 0) {
        container.innerHTML = '<div class="text-center text-muted py-3">尚未选择文件</div>';
        return;
    }

    let html = '';
    for (const [path, info] of selectedFiles) {
        const name = path.split(/[\\/]/).pop();
        const onclickRemove = escapeOnclick(path);
        html += `
            <div class="selected-item">
                <span class="selected-name" title="${escapeAttr(path)}">${escapeAttr(name)}</span>
                <span class="selected-remove" onclick="removeFile('${onclickRemove}')">&times;</span>
            </div>`;
    }
    container.innerHTML = html;
}

function removeFile(path) {
    selectedFiles.delete(path);
    updateSelectionUI();
    renderFileListWithData();
}

// ─── 开始任务 ─────────────────────────────────────
document.getElementById('btnStart').addEventListener('click', async () => {
    if (!settingsCache?.outputDir) {
        alert('请先在设置中配置输出目录');
        return;
    }

    const files = Array.from(selectedFiles.keys());
    document.getElementById('btnStart').disabled = true;
    document.getElementById('btnStart').innerHTML =
        '<span class="spinner spinner-border spinner-border-sm"></span> 提交中...';

    try {
        const res = await fetch('/api/jobs', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ files, outputDir: settingsCache.outputDir }),
        });

        if (!res.ok) {
            const err = await res.json();
            throw new Error(err.error || '创建任务失败');
        }

        const job = await res.json();
        selectedFiles.clear();
        updateSelectionUI();
        browsePath(currentPath);
        startPolling(job.id, true);
    } catch (e) {
        alert('提交失败: ' + e.message);
    } finally {
        document.getElementById('btnStart').innerHTML = '&#9654; 开始批量处理';
    }
});

// ─── 任务管理 ─────────────────────────────────────
async function loadJobs() {
    try {
        const res = await fetch('/api/jobs');
        const jobs = await res.json();
        renderJobs(jobs);
    } catch { }
}

function renderJobs(jobs) {
    const container = document.getElementById('jobList');
    const empty = document.getElementById('jobEmpty');

    if (!jobs.length) {
        container.innerHTML = '';
        empty.style.display = '';
        return;
    }

    empty.style.display = 'none';

    let html = '';
    for (const j of jobs) {
        const statusBadge = getStatusBadge(j.status);
        const progress = j.totalVideos > 0
            ? Math.round(j.completedVideos / j.totalVideos * 100) : 0;
        const actionBtn = (j.status === 'completed' || j.status === 'failed')
            ? `<button class="btn btn-sm btn-success" onclick="downloadJob('${j.id}')">下载</button>
               <button class="btn btn-sm btn-outline-secondary ms-1" onclick="viewLog('${j.id}')">日志</button>`
            : j.status === 'processing'
                ? `<button class="btn btn-sm btn-outline-danger" onclick="cancelJob('${j.id}')">取消</button>`
                : '';

        html += `
            <div class="job-item">
                <div class="job-status">${statusBadge}</div>
                <div class="job-info">
                    <div class="job-title">${j.currentVideo || '等待中...'}</div>
                    <div class="job-detail">
                        ${j.completedVideos}/${j.totalVideos} 视频
                        ${j.totalFaces > 0 ? `| ${j.totalFaces} 张人脸` : ''}
                        ${j.elapsedSeconds ? `| ${formatTime(j.elapsedSeconds)}` : ''}
                        ${j.currentVideoDetail ? `| ${j.currentVideoDetail}` : ''}
                        ${j.errorMessage ? `| <span class="text-danger">${j.errorMessage}</span>` : ''}
                    </div>
                </div>
                <div class="job-actions">${actionBtn}</div>
            </div>`;

        if (j.status === 'processing') {
            startPolling(j.id);
        }
    }
    container.innerHTML = html;
}

function getStatusBadge(status) {
    const map = {
        'pending': ['secondary', '等待'],
        'processing': ['primary', '处理中'],
        'completed': ['success', '完成'],
        'failed': ['danger', '失败'],
        'cancelled': ['warning', '已取消'],
    };
    const [cls, text] = map[status] || ['secondary', status];
    return `<span class="badge bg-${cls}">${text}</span>`;
}

// ─── 轮询进度 ────────────────────────────────────
function startPolling(jobId, showCard) {
    if (pollTimers.has(jobId)) return;

    if (!_logCounters.has(jobId)) {
        _logCounters.set(jobId, 0);
        _logCache.set(jobId, []);
    }

    const timer = setInterval(async () => {
        try {
            const since = _logCounters.get(jobId) ?? 0;
            const res = await fetch(`/api/jobs/${jobId}?sinceLogs=${since}`);
            const job = await res.json();

            // accumulate incremental logs
            if (job.recentLogs?.length) {
                const cached = _logCache.get(jobId) ?? [];
                cached.push(...job.recentLogs);
                _logCache.set(jobId, cached);
            }
            _logCounters.set(jobId, job.logCount ?? 0);
            // pass accumulated logs for rendering
            job.recentLogs = _logCache.get(jobId) ?? [];

            // update progress card
            renderProgress(job);
            renderLogCard(job);

            // show progress card if job is still active (handles page refresh)
            if (job.status === 'processing' || job.status === 'pending') {
                document.getElementById('progressCard').style.display = '';
            }

            // update jobs list
            loadJobs();

            if (job.status === 'completed' || job.status === 'failed' || job.status === 'cancelled') {
                clearInterval(timer);
                pollTimers.delete(jobId);
                _logCache.delete(jobId);
                _logCounters.delete(jobId);
                document.getElementById('progressCard').style.display = 'none';
            }
        } catch { }
    }, 1000);

    pollTimers.set(jobId, timer);
    if (showCard) {
        document.getElementById('progressCard').style.display = '';
    }
}

function renderProgress(job) {
    const container = document.getElementById('progressContent');
    const videoProgress = job.currentVideoFrames > 0
        ? Math.round(job.currentVideoProcessed / job.currentVideoFrames * 100) : 0;
    const batchProgress = job.totalVideos > 0
        ? Math.round(job.completedVideos / job.totalVideos * 100) : 0;

    container.innerHTML = `
        <div class="mb-2 small text-muted">整体进度 (${job.completedVideos}/${job.totalVideos} 视频)</div>
        <div class="progress mb-3" style="height:8px">
            <div class="progress-bar" style="width:${batchProgress}%"></div>
        </div>

        <div class="mb-1 small text-muted">
            当前: <strong>${job.currentVideo || '-'}</strong>
        </div>
        <div class="progress mb-2" style="height:6px">
            <div class="progress-bar bg-info" style="width:${videoProgress}%"></div>
        </div>

        <div class="small">
            ${job.currentVideoDetail || '等待处理...'}
        </div>
        <div class="small text-muted mt-1">
            已发现 ${job.totalFaces} 张人脸
        </div>`;
}

// ─── 日志卡片 ────────────────────────────────────
let _logAutoScroll = true;

function renderLogCard(job) {
    const row = document.getElementById('logCardRow');
    const content = document.getElementById('logCardContent');
    const link = document.getElementById('logDownloadLink');

    if (!job?.recentLogs?.length) {
        row.style.display = 'none';
        return;
    }

    row.style.display = '';
    link.style.display = job.logFilePath ? '' : 'none';
    link.href = `/api/jobs/${job.id}/log/download`;

    // only auto-scroll if user is already near the bottom
    const wasAtBottom = content.scrollHeight - content.scrollTop - content.clientHeight < 40;

    content.innerHTML = job.recentLogs.map(l => `<div class="log-line">${escapeAttr(l)}</div>`).join('');

    if (wasAtBottom) {
        content.scrollTop = content.scrollHeight;
        _logAutoScroll = true;
    }
}

// user scrolled up → disable auto-scroll; if they scroll back to bottom → re-enable
(function initLogScroll() {
    const el = document.getElementById('logCardContent');
    if (el) {
        el.addEventListener('scroll', () => {
            const atBottom = el.scrollHeight - el.scrollTop - el.clientHeight < 40;
            _logAutoScroll = atBottom;
        });
    }
})();

// ─── 操作 ─────────────────────────────────────────
async function viewLog(jobId) {
    try {
        const res = await fetch(`/api/jobs/${jobId}/log`);
        const data = await res.json();
        const content = document.getElementById('logCardContent');
        const row = document.getElementById('logCardRow');
        const link = document.getElementById('logDownloadLink');
        row.style.display = '';
        link.style.display = '';
        link.href = `/api/jobs/${jobId}/log/download`;
        content.innerHTML = escapeAttr(data.log);
        content.scrollTop = content.scrollHeight;
        _logAutoScroll = true;
    } catch { }
}

async function downloadJob(jobId) {
    // open download in new tab
    window.open(`/api/jobs/${jobId}/download`, '_blank');
}

async function cancelJob(jobId) {
    try {
        await fetch(`/api/jobs/${jobId}`, { method: 'DELETE' });
        loadJobs();
    } catch { }
}

// ─── 工具 ─────────────────────────────────────────
function formatSize(bytes) {
    if (bytes >= 1073741824) return (bytes / 1073741824).toFixed(1) + ' GB';
    if (bytes >= 1048576) return (bytes / 1048576).toFixed(1) + ' MB';
    if (bytes >= 1024) return (bytes / 1024).toFixed(0) + ' KB';
    return bytes + ' B';
}

function formatTime(seconds) {
    const m = Math.floor(seconds / 60);
    const s = Math.floor(seconds % 60);
    return m > 0 ? `${m}分${s}秒` : `${s}秒`;
}
