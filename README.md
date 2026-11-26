# LIVP 实况相册 (LiveAlbum)

Windows 上直接浏览 iPhone 导出的 `.livp` 实况照片，以及同目录的 HEIC / JPG / PNG
普通照片和 GIF 动图。全部在本机处理，不联网、不上传，原始照片只读。

只依赖系统自带的 .NET Framework 4.8 —— 最终用户零安装。

## 直接使用（不编译）

`dist\` 里是已编译好的可运行版本，下载整个目录双击 `LiveAlbum.exe` 即可：

```
dist\LiveAlbum.exe       主程序
dist\LiveAlbum.exe.config
dist\ffmpeg.exe          实况/动图播放用，请勿删除
dist\logo-256.png
dist\使用说明.txt
```

程序未做代码签名，Windows 可能提示「已保护你的电脑」，点「更多信息 → 仍要运行」。

## 构建

需要 [.NET SDK 7](https://dotnet.microsoft.com/download)（仅编译期使用）：

```bat
build.bat
```

产物在 `dist\`：`LiveAlbum.exe` + `ffmpeg.exe` + 图标 + 使用说明。

## 关于 ffmpeg

`ffmpeg.exe`（约 64 MB，GPL 构建）放在 `dist\ffmpeg.exe`，随仓库一起提供，开箱即用。
重新构建时 `build.bat` 会从 `tools\ffmpeg.exe` 取一份复制过去 —— 该副本为免仓库双份
体积而被忽略，需要重建时请自行放入 `tools\ffmpeg.exe`。

缺失时程序仍能启动，但实况片段与动图无法播放。需要 `libx264` 与 HEVC 解码能力。

## 目录

```
src/            WPF 应用（net48，C# 9）
  Core/         扫描、缓存、解码、转码（无 UI 依赖）
  UI/           窗口与控件，颜色全部走 Theme 令牌
  Interop/      单实例、文件关联、Win32
tests/          自包含测试运行器（T-01..T-22，无测试框架依赖）
dist/           已编译的可运行版本（含 ffmpeg.exe）
tools/          构建/截图脚本（ffmpeg.exe 副本被忽略，见上）
assets/         应用图标与 logo 源图
```

## 测试

```bat
dotnet run --project tests\LiveAlbum.Tests.csproj -c Release -- <样本目录>
```

样本目录需含 `4 .livp + 1 .heic + 2 .jpg + 2 .gif + 1 未配对 .mov`，共扫描出 9 项。
测试样本是真实照片，不进仓库；用你自己的照片按此结构拼一个目录即可。

## 关键设计

- **原始照片严格只读**：不移动、不改名、不修改，只读取。
- **缓存**在 `%LOCALAPPDATA%\LiveAlbum\cache\<md5-id>\`，含 `poster.jpg` / `clip.mp4` /
  `meta.ini`。缓存被删会自动重建。
- **两段式索引**：先扫描并复用缓存，封面按可见优先出一张，片段只在需要时才转码。
  419 个文件的中位启动路径是扫描 + 缓存命中，不做任何解码。
- **日志**只记文件名，不记完整路径；可在设置里关闭。

## 授权

本仓库代码以 Apache-2.0 发布（见 `LICENSE`）。

注意 `dist\ffmpeg.exe` 为 GPL 构建，其分发受 GPL 约束，与本项目代码的授权相互独立；
若二次分发 `dist\`，需一并遵守 GPL（提供相应源码或指向官方来源）。