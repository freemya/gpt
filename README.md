# GPT 本地电脑助手（Windows 便携桌面版）

这是一个 Windows 原生 WinForms 程序，不是 ChatGPT 网页套壳，也不是安装包。

## 当前版本功能

- 中文桌面聊天界面。
- 通过本机 Ollama `/api/chat` 接入模型，不需要 OpenAI API Key。
- 支持 Ollama 工具调用（模型本身必须支持 tools）。
- 查看可见窗口、窗口标题和进程列表。
- 截取整个虚拟桌面并保存 PNG 到程序目录下的 `Screenshots`。
- 在用户逐项确认后，切换窗口、启动程序、鼠标点击、输入文本和按下常用按键。
- 可停止正在进行的模型请求。
- 不申请管理员权限。

## 便携运行

GitHub Actions 在 `portable-desktop` 分支每次更新时自动构建 Windows x64 自包含 ZIP：

1. 打开本仓库 Actions。
2. 下载最新一次成功运行中的 `GPT-Local-Desktop-win-x64-portable` Artifact。
3. 解压 ZIP 到任意目录。
4. 双击 `GPT本地电脑助手.exe`。

程序自带 .NET Runtime，不需要安装 .NET、Python 或 Node，不创建安装向导。运行时配置和截图保存在程序目录。请将程序解压到有写入权限的目录。

## 模型连接

默认连接：
- Ollama 地址：`http://localhost:11434`
- 模型：`qwen3.8:27b`

先启动 Ollama，再运行桌面程序。可以在顶部修改服务地址和模型名称。若模型不支持 Ollama tools，仍可普通聊天，但不会自动执行电脑工具。

## 安全边界

- 窗口列表、进程列表和截图属于观察操作。
- 切换窗口、启动程序、点击、输入和按键每次都会弹出确认框。
- 当前版本不提供任意 PowerShell/CMD 执行、不提供删除文件、不提供注册表修改，也不申请管理员权限。
- 鼠标和键盘操作作用于当前 Windows 桌面；操作前请确保前台窗口正确。
- 截图可能包含私人信息，保存在本机程序目录，不会自动上传。

## 当前限制

这是可运行的早期版本，不是最终全功能电脑代理。截图目前只保存到本机，并没有把图像内容传给模型，因此模型不能仅凭截图路径识别屏幕内容。下一阶段需要增加截图视觉输入、UI Automation 控件树、操作日志和更完善的任务执行状态。

## 开发环境

- .NET 10 SDK
- Windows Forms
- Windows x64

## 上游项目与许可

本项目参考 Windows 原生桌面自动化设计。相关上游项目：
https://github.com/EVSkyFall/Windows-Computer-Use-MCP

上游项目采用 Apache-2.0；本仓库的新增代码和引用内容需按各自许可证保留声明。
