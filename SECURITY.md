# 安全说明

## 本仓库不包含任何密钥

当前版本不包含云好友、聊天或账号注册后端代码，也不引入任何服务端密钥。
启动器只需要访问 Roblox 官方接口、GitHub 更新接口，以及用户主动打开的网页。

## 客户端本地数据

| 文件 | 内容 | 保护方式 |
|---|---|---|
| `%LOCALAPPDATA%\RbxLite\accounts.json` | Roblox 账号 + 密码 | Windows DPAPI（CurrentUser） |
| `%LOCALAPPDATA%\RbxLite\Settings.json` | 启动器设置 | 明文（只在本地） |

DPAPI 加密的数据换机器或换 Windows 账户都解不开。

## 报告问题

发现安全问题时请走 GitHub 的私密漏洞报告（Security → Report a vulnerability），
不要在公开 issue 里贴密钥或账号信息。
