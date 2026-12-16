# 联通云手机 · Windows 桌面客户端

WinForms + WebView2 的联通云手机桌面客户端。多窗口各自独立账号，窗口可以排列、置顶、最小化到通知区域，支持全局老板键、云机分辨率档位、双向剪贴板与 Token 导入导出。

**非联通官方发行。** 只承载官方网页，不修改业务数据、不接管计费、不伪造设备或登录。

## 功能

| 功能 | 说明 |
|---|---|
| 多账号窗口 | 每个账号一个独立 WebView2 数据目录，登录资料互不可见；可同时开多个窗口 |
| 排列 | 自动侧边相接、上边对齐；排列时整组移动，单窗口仍可独立缩放 |
| 置顶 | 按窗口独立生效，勾选哪个窗口哪个置顶 |
| 通知区域 | 最小化到通知区域，任务栏不占位；支持按账号恢复与全部恢复 |
| 老板键 | 全局热键（默认 `Ctrl+Alt+H`）隐藏/恢复所有客户端窗口，可自定义组合 |
| 窗口尺寸 / 缩放 | 窗口尺寸预设只改电脑端显示区域；缩放只作用于页面显示 |
| 云机分辨率 | 通过官方播放器菜单选择自适应 / 720×1280 / 1080×1920 |
| 后台保活 | 可选屏蔽官方页面的可见性退出判定，与定时刷新彼此独立 |
| 定时刷新 | 仅在适配器确认手机断开时刷新 |
| 电脑 → 云机 | 通过官方播放器 SDK 发送文本，带一次性剪贴板租约 |
| 云机 → 电脑 | 仅当前前台窗口接收，需显式开启 |
| Token 导入导出 | 读写官方站点 `baseInfo`，同时以 DPAPI 加密副本保存在本机 |
| 适配器状态 | 展示 UA、方向、视口、视频几何、SDK 能力等只读诊断信息 |

## 安全边界

- 所有脚本注入、剪贴板与 Token 操作只对 `https://uphone.wo-adv.cn` 生效。
- 宿主只调用固定方法白名单，不执行页面提供的任意命令。
- Token 副本用当前 Windows 用户的 DPAPI 加密（附加账号 ID 熵），文件在 `TokenVault/<账号ID>.dpapi`。
- 不内置任何账号、Token 或签名材料。
- 剪贴板只在官方云机页面且窗口在前台时可用。

## 环境

- Windows x64，.NET Framework 4.8。
- WebView2 Evergreen Runtime（**需要系统已安装**，不随包分发安装器）。
- 构建需要 `Framework64\v4.0.30319\csc.exe`（系统自带）与网络（首次下载 WebView2 包，之后走缓存）。

## 构建

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -OutputDirectory .\dist
```

- 构建前会校验 WebView2 包的 SHA-256，不匹配直接停止。
- `-SelfTest` 追加离线自测并输出 `self-test.json`。
- 输出目录已有 `self-test*.json` 时会拒绝覆盖，需换目录或显式 `-CleanDist`。

## 可选：本地云手机入口

工具栏「打开本地云手机」默认不联系任何地址。需要时用环境变量指定：

```bat
set UP_LOCAL_PANEL=http://127.0.0.1:8000/
set UP_LOCAL_PANEL_EXE=C:\path\to\YourClient.exe
```

未设置时点击只提示如何配置，不影响联通云机功能。

## 测试

```powershell
node tests\site-adapter-clipboard.test.js        :: 剪贴板路由、Vue/DOM 身份、生命周期
powershell -File tests\Verify-Release.ps1        :: 发布产物检查
```

`build.ps1 -SelfTest` 会跑 53 项离线用例，覆盖账号隔离、排列几何、通知区域、老板键、DPAPI 往返、Token 长度上限、剪贴板边界等，全程 `networkUsed=false`。

## 目录

```
build.ps1                构建：校验依赖 → csc 编译 → 打包 → 可选自测
src/
  MainWindow.cs          窗口、WebView2、菜单、剪贴板、Token、排列、老板键
  Program.cs             进程入口、单实例、全局热键、通知区域、窗口协调
  Storage.cs             账号配置与 DPAPI Token 保险库
  Dialogs.cs             账号、Token、间隔等对话框
  ClipRoomDialog.cs      临时剪贴房间（手动兜底）
  UiTheme.cs             自绘主题
  site-adapter.js        注入官网页面的适配与能力探测
tests/                   离线自测与验收脚本
```

## 已知限制

- 托盘图标的物理双击与右键菜单未在隔离桌面上做真实点验（自动化工具拒绝向独立托盘表面注入输入）。
- 通知区域最小化在部分 shell 定制环境下，图标可能需要展开折叠区才能看到。
- 官方网页改版可能影响快捷进入、分辨率与剪贴板脚本；脚本匹配不到时会提示手动操作，不会猜测点击。
- 后台保活不能绕过官方服务端连接时限，锁屏与网络中断仍可能导致断开。

## 更多

- [`ITERATION-NOTES.md`](ITERATION-NOTES.md)：如何判断最终版、账号数据位置、踩坑记录、验证方法与清理记录。
- [`CHANGELOG.md`](CHANGELOG.md)：逐版本变更。

## 许可

个人自用项目。使用前请遵守联通云手机的服务条款；因使用产生的账号、计费与合规后果由使用者自行承担。
