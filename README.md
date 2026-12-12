# Rx | NeL

> 轻量、好用、不折腾的 Roblox 启动器 —— Windows / WPF / .NET 8

![platform](https://img.shields.io/badge/platform-Windows%2010%2F11-35e0a1)
![.NET](https://img.shields.io/badge/.NET-8.0-512bd4)
![license](https://img.shields.io/badge/license-MIT-35e0a1)
![release](https://img.shields.io/github/v/release/XingChenDaHai-OvO/RxNeL?color=35e0a1)

启动 Roblox、多开、改 FastFlags、换字体、管账号、看最近玩过的游戏 —— 全在一个界面里，不塞广告也不改你的系统。

![概览](shots/tab0-概览-dark.png)

---

## 为什么用它

| | Rx \| NeL | 官方启动器 | 其它启动器 |
|---|---|---|---|
| 界面流畅度 | 懒加载 + 预热，切换 7–60 ms | — | — |
| 多开 | 一键开关 | 不支持 | 部分支持 |
| FastFlags | 预设 + 手填，自动备份 | 不支持 | 支持 |
| 模组 / 字体 | 覆盖式安装，一键还原 | 不支持 | 部分支持 |
| 账号记录 | 本机加密（DPAPI） | 需重新登录 | 不支持 |
| 最近玩过 | 读日志 + 图标，点击直启 | 只能上网页看 | 少见 |
| 接管协议 | HKCU 覆盖，免管理员 | — | 需要 |
| 安装包 | 2.3 MB，免管理员 | — | — |

## 功能

### 启动与多开

- 找到最新客户端版本，写入配置后直接拉起 `RobloxPlayerBeta.exe`
- 多开：释放单实例锁，同时跑多个客户端
- 启动后可自动最小化

### 引擎（FastFlags）

- 常用预设：帧率上限、画质、阴影、遥测等
- 手填任意 Flag，写入 `ClientSettings\ClientAppSettings.json`
- 原文件自动备份为 `*.rbxlite.bak`，随时还原

### 内容与外观

- **模组**：按客户端目录结构覆盖文件，卸载即还原
- **字体**：75+ 字体可选，支持自定义字体文件，中文回退字体保留
- **启动器背景**：任意图片 + 遮罩浓度；浅色主题自动转深色玻璃，文字不会糊

![外观](shots/setting-appearance-dark.png)

### 账号

- 记住账号与密码，密码用 Windows DPAPI 加密，只存本机
- 用户名会校验 Roblox 是否存在，密码仅本机保存
- 头像、显示名、ID 自动拉取

### 功能页

![功能](shots/tab1-功能-dark.png)

- **最近玩过**：扫描本地日志得到 placeId，补全名字与图标，**左键直接启动**（`roblox://` deep link，复用客户端登录态），右键打开网页
- **Robux 充值**：直达 3fplayer 充值页，地址可在设置里改
- **快捷入口**：官网 / 账户设置 / 交易记录

### 好友（可关闭）

- **局域网好友**：同网段自动发现，显示在线与 Roblox 运行状态，支持群聊、图片、链接识别
- **云好友**：启动器 ID（`RX-XXXXXX`）互加，跨网络私聊（走自己的 Supabase）
- 默认关闭，不监听任何端口 —— 不会每次启动弹防火墙

![好友](shots/tab2-好友-dark.png)

### 设置

| 分区 | 内容 |
|---|---|
| 通用 | 主题、行为、排查开关、浮窗热键、云后端、代理、语言、更新 |
| 接管 | 一键接管 / 恢复 `roblox-player`，显示当前命令 |
| 引擎 | FastFlags 预设与手填 |
| 内容 | 模组目录与覆盖 |
| 美化 | 字体、显卡偏好、启动器背景 |
| 日志 | 客户端与启动器日志（虚拟化，不卡） |

![设置](shots/tab3-设置-dark.png)

### 其它

- 深色 / 浅色主题，全部自定义控件（不会冒出白底系统弹窗）
- 常驻小窗 HUD（版本 / 多开 / 账号数 / 运行时长）+ 全局热键
- 自更新：绿色版替换 exe；安装版静默跑安装包（版本号与卸载器一起更新）
- 网络诊断：读最近一局日志，显示数据中心、传输方式、服务器 IP、实测延迟

## 安装

### 安装版（推荐）

下载 `RxNeL-Setup-x.y.z.exe`，双击装到 `%LOCALAPPDATA%\Programs\RxNeL`，**不需要管理员权限**。

- 开始菜单 + 可选桌面快捷方式
- 可选接管 `roblox-player` 协议
- 自带卸载器，会清掉协议键，不留死链

### 绿色版

下载 `RxNeL.exe` 直接运行。需要 .NET 8 桌面运行时（Windows 10 1809+ 多数已自带）。

## 构建

```bat
git clone https://github.com/XingChenDaHai-OvO/RxNeL.git
cd RxNeL
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

打安装包（需要 [Inno Setup 6](https://jrsoftware.org/isinfo.php)）：

```bat
"%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" installer\RxNeL.iss
```

## 自检与调试

```bat
RxNeL.exe --selftest          :: 70 项自检
RxNeL.exe --perftest          :: 启动与切页耗时
RxNeL.exe --recent            :: 最近玩过的解析结果
RxNeL.exe --netdiag           :: 数据中心 / 服务器 / 延迟
RxNeL.exe --update-mode       :: 当前是安装版还是绿色版
RxNeL.exe --uitest <目录>     :: 渲染全部界面截图
```

## 技术

- **.NET 8 + WPF**，无第三方 UI 框架，主题走 `DynamicResource` 字典
- 懒加载页面 + 启动预热：首帧约 1 s，切页 7–60 ms
- 遵循 Bloxstrap 的启动语义：`roblox-player:` URI **原样**传给客户端。加引号会改变客户端的加入路径，实测能把 60 ms 拖到 990 ms
- 本地数据放在 `%LOCALAPPDATA%\RbxLite\`

## 数据与隐私

| 文件 | 内容 | 保护 |
|---|---|---|
| `accounts.json` | Roblox 账号密码 | Windows DPAPI |
| `profile.json` | 好友档案 | Windows DPAPI |
| `Settings.json` | 启动器设置 | 明文（仅本地） |
| `recent.json`、`Cache\icons` | 最近玩过 | 本地 |

不收集遥测。云好友是可选的，不配置就只访问 Roblox 官方接口。

## 许可

[MIT](LICENSE)。本项目与 Roblox Corporation 无关。

## 更新记录

见 [CHANGELOG.md](CHANGELOG.md)。
