# GPT 本地电脑助手（便携桌面版）

这是一个 Windows 原生桌面程序，不是 ChatGPT 桌面版网页壳，也不需要安装程序。

## 当前开发状态

第一阶段桌面壳已建立：
- Windows 原生 WinForms 中文界面。
- 连接本机 Ollama 聊天接口（默认地址 `http://localhost:11434`）。
- 可配置模型名称。
- 截取主屏幕并保存到程序目录下的 `Screenshots`。
- 查看当前 Windows 进程。
- 可停止正在进行的模型请求。
- 不申请管理员权限。

**当前属于基础预览版**：尚未实现 GPT 自动调用电脑工具，也没有 ChatGPT 账户订阅登录功能。后续将加入经过用户确认的文件、窗口、鼠标键盘和命令工具。不要将本版本视为已完成的全自动电脑代理。

## 运行方式

发布包是 Windows x64 自包含便携 ZIP：
1. 下载 GitHub Actions 生成的 `GPT-Local-Desktop-win-x64-portable.zip`。
2. 解压到任意文件夹。
3. 双击 `GPT本地电脑助手.exe`。
4. 如需聊天，先启动 Ollama，并确认模型名称正确。

不需要安装 .NET Runtime，不写入注册表，不需要安装向导。首次启动可能出现 Windows SmartScreen 提示，请核对下载来源。

## 开发环境

- .NET 10
- Windows Forms
- Windows x64
