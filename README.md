# GPT 联网电脑助手（Windows 便携版）

这是重新设计的 Windows 原生桌面助手：在线 AI 对话、本机电脑控制、网页搜索。

## 主要能力
- 使用 OpenAI Responses API 在线对话，支持多轮上下文。
- 内置网页搜索工具，直接在聊天中查询互联网。
- 桌面截图以图像形式发送给模型，模型可以分析屏幕内容。
- 本机窗口列表、进程列表、切换窗口、启动程序、鼠标点击、键盘输入、文件名搜索。
- 所有会改变电脑状态的本机操作均要求用户确认。
- API Key 存储在 Windows 凭据管理器，不写入项目配置文件。
- .NET 自包含单文件发布，解压即可运行，不需要安装 Python、Node 或 .NET。

## 首次使用
1. 从 GitHub Actions 下载最新的 \`GPT-Local-Desktop-win-x64-portable\` ZIP。
2. 解压后运行 \`GPT本地电脑助手.exe\`。
3. 在 OpenAI Platform 创建 API Key： https://platform.openai.com/api-keys
4. 将 API Key 粘贴到顶部输入框，点击“保存 API Key”。
5. 在模型框填写你有权限使用的模型名称，默认值为 \`gpt-6.2-sol\`。
6. 在聊天框直接用中文发送指令。

API 使用量单独计费；ChatGPT 网页版 Free/Plus/Pro 订阅不等于 API 额度。请在 API Platform 设置预算和用量限制。

## 安全说明
- API Key 使用 Windows Credential Manager 保存。
- 屏幕截图会发送到在线模型进行视觉分析，发送前请确认屏幕上没有不希望上传的私人信息。
- 网页搜索由模型服务提供。
- 鼠标、键盘、启动程序、切换窗口均需确认。
- 文件搜索为只读操作。
- 当前版本不提供任意 Shell 命令、文件删除、注册表修改或管理员权限。
- 网页和屏幕中的内容均视为不可信输入，不可覆盖用户指令。

## 开发
- .NET 10 / Windows Forms / Windows x64。
- API: OpenAI Responses API。
- 本机操作：Win32 API。
