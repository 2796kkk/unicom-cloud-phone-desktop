# 联通云手机 Windows 客户端 · 迭代经验

记录本项目的关键决策、踩过的坑和判断方法。清理历史构建后，这份文档替代逐个翻目录考古。

## 一、如何判断“最后版本”

**不要看目录名，也不只看日期。** 本项目曾产生近百个 `release-*` 目录，命名混乱（`-final`、`-final2`、`-final4` 并存），日期相近。

唯一可靠依据是 `build-info.txt`：

```text
SourceMainWindowSHA256=C69D1043…
SourceProgramSHA256=0961F1C7…
SourceStorageSHA256=F54B6A34…
SourceAdapterSHA256=0A6490E5…
```

把这几行与当前 `src/` 下同名文件的 `Get-FileHash` 对照，**全部匹配的才是当前源码对应的构建**。

最终版（2026-12-14）核对结果：

| 源文件 | 哈希前缀 |
|---|---|
| MainWindow.cs | C69D1043 |
| Program.cs | 0961F1C7 |
| Storage.cs | F54B6A34 |
| site-adapter.js | 0A6490E5 |
| ClipRoomDialog.cs | 33D6D3CA |
| Dialogs.cs | FAD9B425 |
| UiTheme.cs | C580E9EF |

对应 `UnicomPhoneClient.exe` SHA-256 = `FB1A0FBCBD829FA6F129571E10919A533F69BC90A0FC07E187C9FAFC945BB6BA`。

## 二、账号数据在哪里

**不在工程目录，也不在 `%APPDATA%`。**

```text
默认根目录：%LOCALAPPDATA%\UnicomPhoneClient
```

即 `C:\Users\<用户>\AppData\Local\UnicomPhoneClient`，其中：

- `settings.json` — 账号列表、窗口位置、缩放、置顶等
- `BrowserData\` — 未隔离账号的 WebView2 数据
- `IsolatedBrowserData\<账号ID>\` — 隔离账号各自的数据
- `TokenVault\<账号ID>.dpapi` — DPAPI 加密的 Token 副本

可用 `--data-root <路径>` 启动参数改用别的目录（离线验收模式也依赖这个参数）。**清理工程目录不会影响已登录状态**，但删除 `%LOCALAPPDATA%\UnicomPhoneClient` 会丢账号配置。

## 三、构建依赖

- 编译器：系统自带 `Framework64\v4.0.30319\csc.exe`（C# 5 语法，注意不能用 C# 6+ 特性如字符串插值、`?.`）。
- WebView2 包：NuGet `microsoft.web.webview2` 1.0.2592.51，构建前强制校验 SHA-256 = `805C79E0…D91D5B8`。
- 缓存位置：`packages\webview2-1.0.2592.51\package.zip`。有这个 zip 就不需要联网。
- 运行时：目标机必须已安装 WebView2 Evergreen Runtime，**不随包分发**.

## 四、踩过的坑

### 窗口与排列

- **最小化还原位置错乱**：WinForms 最小化会把窗口坐标写成 `-32000,-32000`，污染 `RestoreBounds`。修复顺序必须是：先 `Show Normal` → 应用记录的原始位置 → 再切 `Maximized`。
- **排列后整组错位**：排列过程中若某窗口处于最大化，保存的位置会被最大化尺寸污染。排列时必须先禁止最大化，并加状态保护。
- **14px 视觉缝隙**：不能用 `GetWindowRect` 算相邻，那包含不可见边框。要用 DWM 的可见边框（`DwmGetWindowAttribute` + `DWMWA_EXTENDED_FRAME_BOUNDS`）计算。
- **拖边缩放误触发整组移动**：必须在 `WM_SIZING` 与 `WM_MOVING` 里分别处理，不能共用一套判断。
- **隐藏窗口退出排列丢位置**：隐藏期间快照失效，需要把恢复动作延后到 `deferredPlacements`，等窗口可见后再应用。

### 托盘与通知区域

- `ShowInTaskbar` 切换会重建窗口句柄，重建顺序错了会导致“最小化后找不到窗口”。顺序是：先设 `ShowInTaskbar=false`，再最小化，最后按账号恢复。
- 托盘图标在部分 shell 定制环境下会折叠进溢出区，用户可能以为“图标没了”。
- **自动化工具拒绝向通知区域的独立窗口注入物理点击**（报 `independent_surface_requires_association`）。所以托盘图标的双击/右键菜单**没有经过真实点验**，这是已知未验证项，不要声称已验收。

### WebView2 与脚本

- 脚本注入的守卫必须校验**完整 `location.href`**，不能只校验 origin。用 `document.hasFocus()` 判断前台。
- 宿主只允许调用固定方法白名单（`status/importToken/getToken/setKeepalive/setResolution/getResolution/pasteText/setClipboardActive/takeClipboardText/openClipRoom`），**绝不执行页面传来的任意方法名**。
- 官方页面改版会打破 DOM 选择器。适配器的策略是：匹配不到就返回明确失败码并提示手动操作，**绝不猜测点击**。这条要一直守住。
- `site-adapter.js` 的版本必须和 `MainWindow.cs` 里的调用契约同步更新，否则会静默失败。

### Token

- 官方存储格式：`localStorage["baseInfo"]` → `{ data: { token, ... } }`。写入时**只覆盖 `token` 字段**，同条目的其他字段原样保留。
- 导入前校验三段式 JWT 结构，失败**不写入**、不改动现有登录状态。
- DPAPI 副本用 `DataProtectionScope.CurrentUser` + 账号 ID 作为附加熵，文件路径 `TokenVault\<id>.dpapi`。
- 保险库有大小上限（262145 字节），超限在读文件阶段就拒绝，不要先去 `Unprotect`。

### 剪贴板

- 只在官方云机页面 `#/phone` 且窗口前台时可用。
- 电脑→云机走 `sendClipboardText`；云机→电脑走 `ClipboardMessage` 事件。
- 有 echo 保护：自己发出去的内容再收到时不再回灌。
- 一次性接收要能被 `blur`/`pagehide`/`hashchange`/`popstate`/可见性变化/断连打断。

## 五、验证方法

```powershell
# 构建 + 自测（会写 self-test.json）
powershell -ExecutionPolicy Bypass -File build.ps1 -OutputDirectory .\dist -SelfTest

# 检查自测是否真的全过且没联网
$j = Get-Content .\dist\self-test.json -Raw | ConvertFrom-Json
$j.passed            # True
$j.networkUsed       # False
$j.results.Count     # 53
@($j.results | Where-Object { -not $_.passed }).Count   # 0
```

适配器测试：

```powershell
node tests\site-adapter-clipboard.test.js
```

离线 UI 验收必须显式给 `--data-root` 指向**非默认目录**，否则程序拒绝进入离线模式——这是防止误把验收环境当成真实账号设计的。

## 六、本次清理（2026-12-16）

删除前共有 699.68 MB、约 90 个历史构建目录。清理原则：

| 类别 | 处理 |
|---|---|
| 最终版 `audit-scratch/review-20261214-i` | 复制到 `release-final-20261214` 后删除原目录 |
| 全部 `release-*` 历史构建 | 删除（源码与经验已在本文档和 GitHub） |
| `dist` / `dist-final` / `dist-validated` | 删除（早期构建产物） |
| `packages` 内多个 `extracted-verified-*` 解压副本 | 删除，保留 `package.zip` |
| `packages\webview2-…-52460b…` 哈希后缀目录 | 删除（构建未引用） |
| `audit-scratch` 内临时目录 | 删除 |
| `src` / `tests` / `build.ps1` | **保留** |
| `%LOCALAPPDATA%\UnicomPhoneClient` | **不动** |

所有源码和历史已推送到 https://github.com/2796kkk/unicom-cloud-phone-desktop ，因此删除历史构建不损失任何可恢复内容。
