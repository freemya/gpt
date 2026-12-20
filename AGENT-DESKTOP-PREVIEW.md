# GPT 本地电脑助手：ChatGPT 网页协作预览版

独立的 WinForms + WebView2 项目，不覆盖原有桌面项目。

## 功能
- EXE 内嵌 ChatGPT 网页，使用用户正常登录的网页会话。
- 监听 ChatGPT 回复中的 local-agent-task JSON 代码块并自动捕获。
- 本地助手执行目录列表、UTF-8 文件分段读取、文件写入、CMD 和 PowerShell。
- 读取块大小保存在本机设置中，成功后渐进增加。
- 写文件前备份；写入和命令执行需要用户确认。
- 执行结果可一键填入 ChatGPT 输入框，也可选择自动发送。
- 文件访问限制在工作根目录，默认 D:\GPT。

## 使用
1. Windows 安装 Microsoft Edge WebView2 Runtime。
2. 运行 GPT本地助手-网页对话版.exe。
3. 在内嵌网页登录 ChatGPT。
4. 点击“复制助手协议”，粘贴到 ChatGPT 对话并发送。
5. ChatGPT 输出 local-agent-task 代码块后，右侧自动捕获。
6. 点击执行；写入和命令会先要求确认。
7. 点击回传结果到 ChatGPT，继续下一轮任务。

## 注意
这是通过正常网页会话进行的 UI 桥接，不是官方 API。网页结构变化可能影响代码块捕获和输入框定位。当前版本一次处理一个任务，不提供删除文件或管理员提权。命令以当前 Windows 用户权限运行，请审阅后确认。
