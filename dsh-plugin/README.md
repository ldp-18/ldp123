# DeepSeek Harness 接入

先安装 Windows 版 LDP 公共经验库。插件只使用 Node 内置模块，调用同一用户安装的 `%LOCALAPPDATA%\LdpPublic\LdpPublic.exe`。只在需要的客户端配置中安装一次。

## 桌面版

1. 首次启动 DeepSeek Harness 后完全退出，确认终端能找到桌面版提供的 `dsh` 命令。
2. 在 PowerShell 运行下面一行。若使用客户端的插件管理页，也可以直接安装 `%LOCALAPPDATA%\LdpPublic\dsh-plugin` 这个本地目录。
3. 重新启动客户端并打开本地项目。试问“怎样检查导出的表格？请告诉我检索到的经验标题”。没有匹配时，客户端可能不会显示任何经验。

```powershell
dsh plugin --profile desktop add "$env:LOCALAPPDATA\LdpPublic\dsh-plugin"
```

如需移除插件，请退出客户端，在卸载公共版程序前运行下方命令。

```powershell
dsh plugin --profile desktop remove @local/ldp-public
```

终端版用户把命令中的 `desktop` 改为实际使用的配置名，例如 `tui`。请参阅 [桌面版说明](https://github.com/deepseek-ai/deepseek-harness/blob/master/apps/desktop/README.zh.md)和[本地插件安装说明](https://github.com/deepseek-ai/deepseek-harness/blob/master/docs/user/develop/basic/publish.zh.md)。

## 数据边界

- 本地项目收到用户消息时，插件将文本和工作目录送到本机程序检索，不会把附件、项目文件或历史对话交给检索程序。
- 检索结果会加入当前 DSH 对话，可能随会话发送给所选模型服务。请勿保存敏感信息。说“这次不记录”即可跳过本轮检索和保存。
- 经验只是参考。模型完成验证后，可通过 `ldp_public_save` 向本机提交一次脱敏方法。是否调用取决于模型和客户端授权。插件本身不访问网络，也不代用户公开投稿。
- 远程项目、网络路径、检索程序不可用或当前工作目录改变时，插件会跳过接入或拒绝保存。
