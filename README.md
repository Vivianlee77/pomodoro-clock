# 番茄时刻

适用于 Windows x64 的中文番茄钟，集成待办、专注统计和本地记录。

## 运行

在 [GitHub Releases](https://github.com/Vivianlee77/pomodoro-clock/releases/latest) 下载 Windows x64 免安装 ZIP，解压后双击 `PomodoroClock.exe`。运行包包含 .NET 运行时，应用无需安装或登录。也可以克隆此仓库，用下方的打包命令生成运行包。

发行包未做 Authenticode 签名。首次运行时，Windows 可能显示未知发布者提示。可以用 `.sha256` 文件核对 ZIP 的 SHA-256。

## 功能

- **专注计时**。默认 25 分钟专注、5 分钟短休息、15 分钟长休息，每完成 4 个番茄进入长休息。可以暂停、继续、重置或跳过，也可分别开启自动开始专注和休息。
- **待办**。添加、编辑、完成、恢复和删除待办。开始专注前可以关联一个待办，记录保留当时的任务名称。
- **记录与统计**。查看今日投入、每日目标及最近 7 天的番茄数。记录可按近 7 天、30 天或全部筛选，并导出当前范围为 CSV。
- **桌面使用**。支持声音提醒、系统托盘通知和窗口置顶。默认关闭窗口后留在托盘，双击托盘图标返回，右键可暂停、继续或退出。
- **恢复**。应用保存运行中的截止时间和暂停进度。重新打开时恢复计时，或记录已经到期的专注。重新打开后下一段等待手动开始。暂停期间不计入专注，跳过或重置的专注不会进入历史。

使用 `Ctrl+1` 至 `Ctrl+4` 切换四个页面。未在输入框或按钮内操作时，可以用空格键开始或暂停。

## 数据

数据文件位于 `%LOCALAPPDATA%\PomodoroClock\data.json`，可以从设置打开目录。应用同时保留最近一次保存的备份 `data.json.bak`。如果要迁移到另一台电脑，从托盘退出应用后复制数据文件即可。应用无需账号，数据存储和处理均在本机完成。

## 开发

需要 Windows 和 .NET 10 SDK。应用使用 WPF 和 Windows 托盘组件。

```powershell
dotnet run --project src/PomodoroClock
dotnet run --project checks/PomodoroClock.Checks
dotnet run --project checks/PomodoroClock.Checks -- --ui artifacts/previews
.\scripts\package.ps1
```

第三条命令启动桌面界面检查并保存页面预览。最后一条生成 Windows x64 免安装 ZIP 及其校验文件。
