# 净空 ClearMind

[![Windows 测试](https://github.com/677762/ClearMind/actions/workflows/windows.yml/badge.svg)](https://github.com/677762/ClearMind/actions/workflows/windows.yml)

Windows 11 x64 本地磁盘工具。可以先看哪个文件夹最占空间，再了解具体文件的用途。“磁盘清理”提供 Temp 分类扫描和快速扫描两种模式。所有文件默认不选，清理前必须手动确认。

**[下载 Windows 便携包](https://github.com/677762/ClearMind/releases/download/v0.2.0-preview.1/ClearMind-v0.2.0-preview.1-win-x64.zip)**　·　[预发布页与 SHA-256](https://github.com/677762/ClearMind/releases/tag/v0.2.0-preview.1)　·　[使用说明](docs/guide.md)　·　[14 项验收记录](docs/acceptance.md)

解压后双击 `ClearMind.exe`。无需安装 .NET、登录或联网。v0.2.0-preview.1 尚未签名。遇到未知发布者提示，请先依照[使用说明](docs/guide.md)核对来源和校验值。

![净空首页，显示一块磁盘的容量和三个工具入口](docs/home.png)

## 第一次使用

1. 从“空间分析”选择本机文件夹，查看第一层子文件夹排行和整个目录中的大文件 Top 20。可随时停止并查看部分结果。
2. 点“鉴定此文件”或拖入单个文件，查看用途、判断依据和删除影响。可以在资源管理器中定位文件，自行决定怎么处理。
3. 点“Temp 分类扫描”，查看临时目录和子目录的分类占用。可筛选、整类选择或逐文件勾选。按 Esc 可以退出确认框，重新扫描会清空选择。

<details>
<summary>查看空间分析和文件鉴定的界面</summary>

![第一层子文件夹按总大小排行](docs/folders.png)

![所选目录内的大文件排行](docs/files.png)

![鉴定光盘镜像时仅解释用途和影响](docs/inspect.png)

</details>

## Temp 分类扫描

只统计当前用户的 `%LOCALAPPDATA%\Temp` 和可访问子目录。每个项目都会归入以下一组，已测占用包含禁止项。未计量的目录和文件单独计数。

- **可手选**　旧临时文件、日志和跟踪、部分 pip 解包文件及 Node 编译缓存。确认相关工作已结束再选。
- **不建议删除**　包括安装包、传输数据、组件、近期文件、文档和未知格式。勾选后需单独确认风险，再确认整批清单。
- **禁止清理**　识别出的源码、游戏存档、虚拟磁盘、开发环境、数据库、密钥、系统文件、链接、受保护和无法核验的项目。保护目录不展开。

![用合成样本展示 Temp 分类占用和默认未选状态](docs/temp.png)

详细期限、例外及可能损失见[使用说明](docs/guide.md)。文件名、扩展名和日期只能帮助判断用途。

## 快速扫描

| 当前用户目录的第一层 | 距最后修改至少 | 建议保留的情形 |
| --- | --- | --- |
| `%LOCALAPPDATA%\Temp\*.tmp` | 14 个完整日 | 正在安装、恢复工作或不确定文件用途 |
| `%LOCALAPPDATA%\CrashDumps\*.dmp` | 30 个完整日 | 还在排查闪退或准备提交诊断材料 |

只扫描上述目录的第一层，跳过链接、多硬链接、仅在线文件和受保护项目。没有符合条件的文件时，也能使用空间分析和文件鉴定。设置页可以关闭或清空本机汇总。旧版本已有的保护路径仍生效。

![勾选旧临时文件并保留崩溃转储的示例](docs/selection.png)

**点击“永久删除 N 项”后不经过回收站。** 每次确认仅适用于已核对的这一批。逐项复核时，文件已变化、正在使用或无法确认身份都会跳过。停止后，已经完成的删除无法撤销。清理记录只存时间、规则版本、数量和空间汇总。界面截图使用虚构数据。

## 代码与测试

- [ClearMind.App](src/ClearMind.App) 使用 WPF 和 MVVM，提供导航、清单、确认框、结果和只读工具。
- [ClearMind.Core](src/ClearMind.Core) 负责扫描、鉴定、空间分析与本机存储。扫描和鉴定共用[快速规则](src/ClearMind.Core/Rules.json)与 [Temp 分类规则](src/ClearMind.Core/TempPolicy.cs)。
- [ClearMind.Execution](src/ClearMind.Execution) 仅接受本次确认的批次，通过同一个文件句柄复核并标记删除。[编译检查](build/DeleteGuard)会在界面层与核心层拦截受限的删除接口。
- [独立测试工程](tests/ClearMind.Tests) 在 `artifacts/tests` 下创建隔离样本。[Windows 工作流](.github/workflows/windows.yml) 另外验证真实符号链接、云占位文件、十万文件目录和解压后的程序。演示数据、测试工具和测试目录入口均不进入试用包。

在 Windows x64、.NET 10 SDK 环境中，从仓库根目录运行以下命令。首次还原依赖需要访问 NuGet。

```text
dotnet run --project tests/ClearMind.Tests -c Release
dotnet publish src/ClearMind.App -c Release -p:PublishProfile=Portable -o artifacts/portable
```

要构建只读版，可在发布命令中加 `-p:ReadOnlyBuild=true`。使用 `-p:DemoMode=true` 可生成虚构数据演示版。这两个版本都不引用执行模块，请分别输出到新的目录。常规版本也支持以 `ClearMind.exe --scan` 进入只读会话。

更多测试细节、证据和仍需独立确认的环境见[验收记录](docs/acceptance.md)。
