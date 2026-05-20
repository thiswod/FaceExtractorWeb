# FaceExtractorWeb — 人脸检测批量提取工具

基于 Web UI 的批量视频人脸检测与裁剪工具。上传视频 → 自动提取帧 → AI 人脸检测 → 裁剪输出，全程通过浏览器操作。

## 功能

- 📁 **浏览服务器文件** — 网页端直接浏览和选择服务器上的视频文件
- ⚡ **批量处理** — 一次选择多个视频，排队自动处理
- 🎯 **AI 人脸检测** — 基于 FaceAiSharp + SCRFD 模型，高精度检测
- ✂️ **自动裁剪** — 检测到的人脸自动裁剪为独立图片
- 📦 **一键下载** — 处理完成后打包为 ZIP 下载
- 📋 **实时进度** — WebSocket 轮询展示处理进度和运行日志
- 🔄 **崩溃自愈** — 检测子进程独立运行，崩溃自动重试，不影响主服务

## 环境要求

| 依赖 | 说明 |
|------|------|
| [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) | 运行环境 |
| [ffmpeg](https://ffmpeg.org/download.html) | 视频帧提取，需加入系统 PATH |

### ffmpeg 安装

**Windows:**
1. 从 https://ffmpeg.org/download.html 下载 ffmpeg
2. 解压后将 `bin` 目录添加到系统环境变量 `PATH`
3. 终端运行 `ffmpeg -version` 验证

**Linux (Ubuntu/Debian):**
```bash
sudo apt update
sudo apt install ffmpeg
ffmpeg -version
```

**Linux (CentOS/RHEL):**
```bash
sudo yum install epel-release
sudo yum install ffmpeg ffmpeg-devel
ffmpeg -version
```

**macOS:**
```bash
brew install ffmpeg
ffmpeg -version
```

## 快速开始

### 方式一：直接运行发布包

```bash
# Linux
chmod +x FaceExtractorWeb
./FaceExtractorWeb

# Windows
FaceExtractorWeb.exe
```

### 方式二：源码运行

```bash
git clone https://github.com/your-username/FaceExtractorWeb.git
cd FaceExtractorWeb
dotnet run
```

启动后浏览器打开 **http://localhost:8080** 即可使用。

## 使用说明

1. **浏览文件** — 左侧文件浏览器导航到视频所在目录
2. **选择视频** — 勾选要处理的视频文件（支持 Shift 多选）
3. **设置输出目录** — 点击右上角 ⚙ 设置，配置结果存放路径
4. **开始处理** — 点击「开始批量处理」
5. **查看结果** — 处理完成后点击「下载」获取 ZIP 包

处理过程中可在「运行日志」卡片实时查看检测进度。

## 配置

`appsettings.json`:
```json
{
  "Urls": "http://0.0.0.0:8080",
  "Logging": {
    "Console": {
      "LogLevel": {
        "Default": "Warning",
        "FaceExtractorWeb": "Information"
      }
    }
  }
}
```

## 构建发布

```bash
# 发布到 Linux x64
dotnet publish -c Release -r linux-x64 -o ./publish

# 发布到 Windows x64
dotnet publish -c Release -r win-x64 -o ./publish
```

> 发布后首次启动会检查 ONNX Runtime 原生库是否完整，可在控制台查看诊断信息。

## 技术栈

| 组件 | 技术 |
|------|------|
| 后端框架 | ASP.NET Core 10 Minimal API |
| 前端 | Bootstrap 5 + 原生 JavaScript |
| 人脸检测 | FaceAiSharp + SCRFD + ONNX Runtime |
| 数值计算 | NumSharp |
| 图像处理 | SixLabors.ImageSharp |
| 日志 | Serilog |

## AI 开发说明

本项目由 AI 辅助开发完成。代码在 AI 生成的基础上进行了人工审核、调优和测试，以确保生产环境的稳定性和可靠性。

## License

MIT
