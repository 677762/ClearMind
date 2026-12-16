# 净空 ClearMind

[![Windows](https://github.com/677762/ClearMind/actions/workflows/windows.yml/badge.svg)](https://github.com/677762/ClearMind/actions/workflows/windows.yml)

面向 Windows 11 x64 的本地磁盘工具箱。找出占空间的文件，了解可能的用途，自己决定保留哪些。

**[下载 v0.1 试用包](https://github.com/677762/ClearMind/releases/download/v0.1.0-preview.1/ClearMind-v0.1.0-preview.1-win-x64.zip)**　·　[发布页与校验值](https://github.com/677762/ClearMind/releases/tag/v0.1.0-preview.1)　·　[使用说明](docs/guide.md)　·　[验收记录](docs/acceptance.md)

解压后双击 `ClearMind.exe`。无需安装 .NET、登录或联网。程序尚未签名，当前为预发布版。首次打开只显示本地应用数据所在盘的容量。

![净空主窗口，磁盘容量使用演示值](docs/home.png)

## 从哪里开始

| 想做什么 | 入口 | 能得到什么 |
| --- | --- | --- |
| 看看有没有旧临时文件 | 磁盘清理 → 开始扫描 | 分组清单，展开可查看完整路径、大小、最后修改时间、入选依据和影响 |
| 找出占空间的文件 | 空间分析 → 选择文件夹 | 当前文件夹及子目录中最大的 20 个文件，可停止、定位 |
| 对文件用途没把握 | 文件鉴定 → 选择或拖入一个文件 | 根据路径和属性说明用途与删除影响。无法识别时建议保留 |
| 保护文件夹或关闭历史 | 设置 | 添加文件或目录保护，管理本机批次汇总 |

## 清理边界

只检查当前用户下列目录的第一层，不递归清理，不删除文件夹。

| 路径 | 最短保留期 | 仍需保留的情形 |
| --- | --- | --- |
| `%LOCALAPPDATA%\Temp\*.tmp` | 14 个完整日 | 正在安装、恢复文档或不确定临时数据是否有用 |
| `%LOCALAPPDATA%\CrashDumps\*.dmp` | 30 个完整日 | 还在排查崩溃或准备提交诊断记录 |

所有候选默认不选。勾选后点“核对并清理”只打开确认框。**永久删除不经过回收站**。可按 Esc 取消，或返回清单继续核对。只想预览时可用 `ClearMind.exe --scan` 启动。

![用虚构样本演示仅选择临时文件，保留崩溃转储](docs/selection.png)

扫描和鉴定共用[规则](src/ClearMind/Core/Catalog.cs)。确认后按本次清单逐项检查目录、文件标识、属性、大小、时间和当前保护设置。[执行逻辑](src/ClearMind/Core/Disposition.cs)通过同一文件句柄检查和处理。无法验证、已变化或被占用的项目会跳过。大文件排行和鉴定页均无删除按钮。

记录仅保存在本机，支持关闭与清空。程序不自动清内存、不改注册表、不安装服务。

## 构建与测试

在 Windows x64 上安装 .NET 10 SDK 后，从仓库根目录运行以下命令。首次还原依赖需要访问 NuGet。

```text
dotnet run --project tests/ClearMind.Tests -c Release
dotnet publish src/ClearMind -c Release -p:PublishProfile=Portable -o artifacts/portable
```

测试在 `artifacts/tests` 下创建独立样本，包含硬链接、目录联接和实际删除验证。支持创建符号链接的环境可追加 `-- --require-symlinks`。Windows 工作流会运行这组额外测试。测试程序、演示数据与测试参数均不随便携程序分发。

技术栈为 C#、WPF、.NET 10 与 Windows 文件 API。可参阅[单文件发布](https://learn.microsoft.com/dotnet/core/deploying/single-file/overview)、[卷与文件标识](https://learn.microsoft.com/windows/win32/api/winbase/ns-winbase-file_id_info)和[按句柄设置文件信息](https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-setfileinformationbyhandle)。
