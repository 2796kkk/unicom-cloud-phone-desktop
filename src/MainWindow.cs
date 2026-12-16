using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UnicomPhoneClient
{
    internal sealed class MainWindow : Form
    {
        internal const string Home = "https://uphone.wo-adv.cn/";
        private readonly ClientContext app;
        private readonly Account account;
        private readonly bool offlineUi;
        private readonly WebView2 web;
        private readonly ToolStrip row1 = new ToolStrip();
        private readonly ToolStripComboBox accounts = new ToolStripComboBox();
        private readonly ToolStripComboBox sizes = new ToolStripComboBox();
        private readonly ToolStripComboBox zoom = new ToolStripComboBox();
        private readonly ToolStripDropDownButton accountActions;
        private ToolStripMenuItem refreshMenuItem;
        private ToolStripMenuItem keepaliveItem;
        private ToolStripMenuItem pinMenuItem;
        private ToolStripMenuItem bossHotkeyItem;
        private readonly ToolStripButton pin;
        private readonly ToolStripButton keepalive;
        private readonly ToolStripButton refresh;
        private bool refreshRunning;
        private bool supportsSafeRefresh;
        private bool supportsRemoteResolution;
        private bool phoneConnected = true;
        private readonly ToolStripMenuItem pastePhone;
        private readonly ToolStripMenuItem importToken;
        private readonly ToolStripMenuItem exportToken;
        private readonly ToolStripMenuItem resolutionMenu = new ToolStripMenuItem("云机分辨率");
        private readonly ToolStripMenuItem resolutionAuto = new ToolStripMenuItem("自适应屏幕");
        private readonly ToolStripMenuItem resolution720 = new ToolStripMenuItem("720×1280");
        private readonly ToolStripMenuItem resolution1080 = new ToolStripMenuItem("1080×1920");
        private readonly ToolStripMenuItem orientationMenu = new ToolStripMenuItem("显示方向");
        private readonly ToolStripMenuItem portraitOrientation = new ToolStripMenuItem("竖屏");
        private readonly ToolStripMenuItem landscapeOrientation = new ToolStripMenuItem("横屏");
        private readonly ToolStripButton tile;
        private readonly ToolStripMenuItem tileMenu = new ToolStripMenuItem("排列");
        private readonly ClipRoomSession clipRoomSession = new ClipRoomSession();
        private readonly ToolStripStatusLabel status = new ToolStripStatusLabel();
        private readonly Timer refreshTimer = new Timer();
        private readonly Timer routeProbeTimer = new Timer();
        private readonly Timer saveTimer = new Timer();
        private int routeProbeAttempts;
        private readonly Dictionary<string, TaskCompletionSource<Dictionary<string, object>>> pending = new Dictionary<string, TaskCompletionSource<Dictionary<string, object>>>();
        private bool ready;
        private bool loading;
        private bool updating;
        private bool closing;
        private bool initialized;
        private FormWindowState lastNonMinimizedState = FormWindowState.Normal;
        internal FormWindowState LastNonMinimizedState { get { return lastNonMinimizedState; } }
        internal bool IsClosing { get { return closing; } }
        private ToolStripMenuItem minimizeToTrayItem;
        private bool supportsKeepalive;
        private bool supportsImport;
        private bool supportsExport;
        private bool supportsPaste, supportsCopy;
        private readonly ToolStripMenuItem copyPhone = new ToolStripMenuItem("云机复制到电脑（仅当前前台窗口）");
        private const int ClipboardLimit = 32 * 1024;
        private bool clipboardForeground, clipboardActive, clipboardSyncing, clipboardDirty, clipboardNotice, clipboardTaking;
        private bool clipboardMayBeArmed;
        private int clipboardEpoch, probeVersion;
        private string clipboardCapabilityPage;
        private readonly Dictionary<string, string> clipboardRequests = new Dictionary<string, string>();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        private int generation;
        private ulong activeNavigationId;
        private bool savingWarning;
        private bool applyingOrientation;
        private string orientationScriptId;
        private bool replacingOrientationScript;
        private bool reloadAfterOrientation;
        private const int WmMoving = 0x0216, WmSizing = 0x0214;
        private bool nativeSizing;
        private int confirmedResolution = -1;
        private bool resolutionRestorePending = true;
        private int renderRecoveries;
        internal string AccountId { get { return account.Id; } }
        internal Account Account { get { return account; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect rect, int size);
        [DllImport("user32.dll")] private static extern bool PhysicalToLogicalPointForPerMonitorDPI(IntPtr hwnd, ref Point point);
        private Padding frameInsets;
        internal Padding VisibleFrameInsets()
        {
            if (!IsHandleCreated || !Visible || WindowState != FormWindowState.Normal) return frameInsets;
            try
            {
                NativeRect outer, frame;
                if (!GetWindowRect(Handle, out outer) || DwmGetWindowAttribute(Handle, 9, out frame, Marshal.SizeOf(typeof(NativeRect))) != 0) return frameInsets;
                var start = new Point(frame.Left, frame.Top);
                var end = new Point(frame.Right, frame.Bottom);
                if (!PhysicalToLogicalPointForPerMonitorDPI(Handle, ref start) || !PhysicalToLogicalPointForPerMonitorDPI(Handle, ref end)) return frameInsets;
                var measured = new Padding(start.X - outer.Left, start.Y - outer.Top, outer.Right - end.X, outer.Bottom - end.Y);
                if (measured.Left >= 0 && measured.Right >= 0 && measured.Top >= 0 && measured.Bottom >= 0 && measured.Horizontal < Width && measured.Vertical < Height)
                    frameInsets = measured;
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            return frameInsets;
        }

        internal MainWindow(ClientContext app, Account account, bool offlineUi)
        {
            this.app = app; this.account = account; this.offlineUi = offlineUi;
            Text = account.Name + " · 联通云手机"; Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleMode = AutoScaleMode.Dpi; StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(330, 420); Size = new Size(account.Width, account.Height);
            var savedBounds = new Rectangle(account.X, account.Y, Width, Height);
            Bounds = account.HasPosition
                ? WindowLayout.Visible(savedBounds, Screen.FromRectangle(savedBounds).WorkingArea)
                : WindowLayout.InitialWindowBounds(Screen.PrimaryScreen.WorkingArea, Size, app.OpenWindowCount);
            TopMost = account.Topmost;
            row1.GripStyle = ToolStripGripStyle.Hidden;
            row1.RenderMode = ToolStripRenderMode.System;
            row1.AutoSize = false; row1.Height = 29;
            row1.Padding = new Padding(1, 1, 1, 1);
            accounts.DropDownStyle = ComboBoxStyle.DropDownList; accounts.AutoSize = false; accounts.Width = 96;
            accountActions = new ToolStripDropDownButton("账号") { ToolTipText = "当前账号 " + account.Name + "；点击切换或管理账号窗口" };
            accounts.SelectedIndexChanged += delegate
            {
                if (updating || accounts.SelectedItem == null) return;
                var selected = (Account)accounts.SelectedItem;
                accountActions.ToolTipText = "当前账号 " + selected.Name + "；点击切换或管理账号窗口";
                if (offlineUi) { accountActions.ToolTipText = "离线测试账号；不关联真实账号"; return; }
                app.Store.Config.SelectedId = selected.Id;
                ScheduleSave();
                if (selected.Id != account.Id)
                {
                    app.Open(selected);
                    // This window stays bound to its own account; snap the selector back.
                    updating = true; accounts.SelectedItem = account; updating = false;
                    accountActions.ToolTipText = "当前账号 " + account.Name + "；点击切换或管理账号窗口";
                }
            };
            accountActions.Enabled = !offlineUi;
            accountActions.DropDownItems.Add(new ToolStripMenuItem("新建隔离账号…", null, delegate { AddAccount(); }));
            accountActions.DropDownItems.Add(new ToolStripMenuItem("重命名当前账号…", null, delegate { RenameAccount(); }));
            accountActions.DropDownItems.Add(new ToolStripMenuItem("打开当前账号窗口", null, delegate { OpenSelected(); }));
            accountActions.DropDownItems.Add(new ToolStripSeparator());
            accountActions.DropDownItems.Add(accounts);
            row1.Items.Add(accountActions);
            row1.Items.Add(Button("首页", "打开官方 WAP 页 / 短信登录", delegate { if (offlineUi) Tell("离线布局验收模式不加载网页。"); else NavigateHome(); }));
            row1.Items.Add(Button("刷", "刷新当前网页（Ctrl+Shift+R）", delegate { if (offlineUi) Tell("离线布局验收模式不加载网页。"); else ReloadPage(); }));
            pin = Button("置顶", TopMost ? "当前窗口保持在最上层；点击取消" : "将窗口保持在其他窗口上方", delegate { SetTopmostPreference(!account.Topmost); ScheduleSave(); });
            pin.Checked = TopMost;
            tile = Button("排列", "将已打开的账号窗口侧边相接、顶部对齐；拖动任一窗口可整体移动，再次点击恢复", delegate { if (app.IsTiled) app.RestoreWindows(); else app.TileWindows(); });
            tile.Visible = app.OpenWindowCount > 1;
            sizes.DropDownStyle = ComboBoxStyle.DropDownList; sizes.AutoSize = false; sizes.Width = 112;
            sizes.Items.AddRange(new object[] { "窗口尺寸(自由)", "360×640", "390×760", "430×860" }); sizes.SelectedIndex = 0;
            sizes.SelectedIndexChanged += delegate { if (sizes.SelectedIndex > 0) ApplyPreset(); };
            zoom.DropDownStyle = ComboBoxStyle.DropDownList; zoom.AutoSize = false; zoom.Width = 80;
            zoom.Items.AddRange(new object[] { "50%", "75%", "90%", "100%", "110%", "125%", "150%", "200%" });
            zoom.SelectedIndex = 3;
            zoom.SelectedIndexChanged += delegate { if (!updating) { account.Zoom = Double.Parse(zoom.Text.TrimEnd('%')) / 100; if (ready) web.ZoomFactor = account.Zoom; ScheduleSave(); } };
            importToken = new ToolStripMenuItem("导入 Token…", null, delegate { ShowImport(); });
            exportToken = new ToolStripMenuItem("导出 Token…", null, async delegate { await ExportToken(); });
            var tokenMenu = new ToolStripMenuItem("Token");
            tokenMenu.DropDownItems.Add(importToken);
            tokenMenu.DropDownItems.Add(exportToken);
            tokenMenu.DropDownItems.Add(new ToolStripMenuItem("说明…", null, delegate { ShowHelp(); }));
            keepalive = Button("后台保活", "阻止官方页面隐藏 30 秒后退出播放器；不发送额外网络心跳，云端媒体断流仍会退出", async delegate { await ToggleKeepalive(); });
            keepalive.Enabled = false;
            refresh = Button("定刷",  "独立定时刷新开关；仅站点能确认云机已断开时可用", delegate { if (refreshRunning || (account.AutoRefresh && !supportsSafeRefresh)) StopRefresh(); else if (!supportsSafeRefresh) Tell("定时刷新暂不可用：联通页面未提供可核实的云机断开状态。为避免刷新中断仍在运行的云机，客户端不会猜测或执行刷新。"); else { account.AutoRefresh = !account.AutoRefresh; ConfigureRefresh(); ScheduleSave(); } });
            row1.Items.Add(refresh);
            var more = new ToolStripDropDownButton("⋯");
            more.ToolTipText = "更多云机操作与窗口设置（含最小化到托盘）";
            more.AccessibleName = "更多操作";
            more.DropDownItems.Add(new ToolStripMenuItem("首页", null, delegate { if (offlineUi) Tell("离线布局验收模式不加载网页。"); else NavigateHome(); }));
            more.DropDownItems.Add(new ToolStripMenuItem("刷新当前网页", null, delegate { if (offlineUi) Tell("离线布局验收模式不加载网页。"); else ReloadPage(); }));
            more.DropDownItems.Add(new ToolStripMenuItem("进入我的云机", null, async delegate { await EnterMyCloudPhone(); }) { Enabled = !offlineUi });
                more.DropDownItems.Add(new ToolStripMenuItem("打开本地云手机", null, delegate { OpenLocalCloudPhone(); }) { ToolTipText = "启动本地云手机桌面客户端或面板；地址由 UP_LOCAL_PANEL / UP_LOCAL_PANEL_EXE 指定" });
            tileMenu.Enabled = !offlineUi;
            tileMenu.Click += delegate { tile.PerformClick(); };
            more.DropDownItems.Add(tileMenu);
            minimizeToTrayItem = new ToolStripMenuItem("最小化到托盘", null, delegate { app.MinimizeToTray(this); });
            minimizeToTrayItem.AccessibleName = "最小化到托盘";
            minimizeToTrayItem.ToolTipText = "隐藏当前窗口并移出任务栏；双击右下角通知区图标恢复全部，或右键选择账号恢复。关闭按钮仍关闭窗口。";
            minimizeToTrayItem.AccessibleDescription = minimizeToTrayItem.ToolTipText;
            more.DropDownItems.Add(minimizeToTrayItem);
            pinMenuItem = new ToolStripMenuItem("置顶当前窗口"); pinMenuItem.CheckOnClick = true; pinMenuItem.Checked = account.Topmost;
            pinMenuItem.CheckedChanged += delegate { if (!updating && pinMenuItem.Checked != account.Topmost) SetTopmostPreference(pinMenuItem.Checked); };
            more.DropDownItems.Add(pinMenuItem);
            more.DropDownItems.Add(new ToolStripSeparator());
            resolutionAuto.Click += async delegate { await ApplyRemoteResolution(0); };
            resolution720.Click += async delegate { await ApplyRemoteResolution(1280); };
            resolution1080.Click += async delegate { await ApplyRemoteResolution(1920); };
            resolutionMenu.DropDownItems.AddRange(new ToolStripItem[] { resolutionAuto, resolution720, resolution1080 });
            orientationMenu.DropDownItems.AddRange(new ToolStripItem[] { portraitOrientation, landscapeOrientation });
            portraitOrientation.Click += async delegate { await SetOrientation(false); };
            landscapeOrientation.Click += async delegate { await SetOrientation(true); };
            orientationMenu.Enabled = false; // Enable after the initial document script has been registered.
            SetOrientationSelection();
            SetRemoteResolutionSelection(account.RemoteResolution, false);
            foreach (ToolStripMenuItem item in resolutionMenu.DropDownItems) item.Enabled = false;
            more.DropDownItems.Add(orientationMenu);
            more.DropDownItems.Add(resolutionMenu);
            refreshMenuItem = new ToolStripMenuItem("定时刷新"); refreshMenuItem.CheckOnClick = true;
            refreshMenuItem.Click += delegate
            {
                if (!supportsSafeRefresh) { ConfigureRefresh(); if (!account.AutoRefresh) Tell("定时刷新暂不可用：联通页面未提供可核实的云机断开状态。"); return; }
                if (refreshMenuItem.Checked != refresh.Checked) refresh.PerformClick();
            };
            more.DropDownItems.Add(refreshMenuItem);
            more.DropDownItems.Add(new ToolStripMenuItem("定时刷新间隔…", null, async delegate { await EditIntervals(); }));
            more.DropDownItems.Add(new ToolStripMenuItem("立即停止定时刷新", null, delegate { StopRefresh(); }));
            more.DropDownItems.Add(new ToolStripMenuItem("功能说明", null, delegate { MessageBox.Show(this, "窗口尺寸只改变电脑端显示区域；云机分辨率在播放器中使用官方档位。缩放只作用于页面显示，不改变服务器设备分辨率。\n定时刷新与后台保活彼此独立，均可在工具栏切换。定时刷新只在适配器确认手机断开时执行。", "功能说明", MessageBoxButtons.OK, MessageBoxIcon.Information); }));
            var clipboardMenu = new ToolStripDropDownButton("剪贴板") { ToolTipText = "官方播放器直连；临时房间在更多菜单，需手动打开" };
            pastePhone = new ToolStripMenuItem("粘贴电脑文本到当前云机", null, async delegate { await PasteIntoPhone(); });
            pastePhone.Enabled = copyPhone.Enabled = false;
            copyPhone.CheckOnClick = true;
            copyPhone.CheckedChanged += async delegate
            {
                ClipboardContextChanged();
                SetStatus(copyPhone.Checked ? "已允许本窗口前台云机复制到电脑；切换窗口即暂停。" : "已关闭云机复制到电脑。");
                if (!copyPhone.Checked) return;
                await Task.Yield(); // Return focus after the native dropdown closes.
                if (IsClipboardForeground() && ClipboardPage() != null) web.Focus();
            };
            clipboardMenu.DropDownItems.Add(pastePhone);
            clipboardMenu.DropDownItems.Add(copyPhone);
            clipboardMenu.DropDownOpening += async delegate { if (ClipboardPage() != null && (!supportsPaste || !supportsCopy)) await ProbeAdapter(false); };
            row1.Items.Add(clipboardMenu);
            more.DropDownItems.Add(ClipRoomDialog.CreateMenuItem(this, clipRoomSession, OpenClipRoomOnCloud));
            more.DropDownItems.Add(new ToolStripMenuItem("适配器状态", null, async delegate { await ProbeAdapter(true); }));
            keepaliveItem = new ToolStripMenuItem("后台保活");
            keepaliveItem.CheckOnClick = true; keepaliveItem.CheckedChanged += async delegate { if (!updating && keepaliveItem.Enabled && keepaliveItem.Checked != keepalive.Checked) await ToggleKeepalive(); };
            more.DropDownItems.Add(keepaliveItem);
            bossHotkeyItem = new ToolStripMenuItem("老板键设置…", null, delegate { app.ConfigureBossHotkey(this); });
            more.DropDownItems.Add(bossHotkeyItem);
            more.DropDownItems.Add(new ToolStripMenuItem("数据与快捷键", null, delegate { ShowHelp(); }));
            more.DropDownItems.Add(tokenMenu);
            more.DropDownItems.Add(new ToolStripSeparator());
            more.DropDownItems.Add(new ToolStripLabel("窗口尺寸"));
            more.DropDownItems.Add(sizes);
            more.DropDownItems.Add(new ToolStripLabel("网页缩放"));
            more.DropDownItems.Add(zoom);
            row1.Items.Add(more);
            var strip = new StatusStrip { SizingGrip = true }; status.Spring = true; status.TextAlign = ContentAlignment.MiddleLeft; status.Text = "正在初始化…"; strip.Items.Add(status);
            UiTheme.ApplyMainWindow(this, row1, null, strip);
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
            web.GotFocus += delegate { ClipboardContextChanged(); };
            web.LostFocus += delegate { ClipboardContextChanged(); };
            var toolbar = new Panel { Dock = DockStyle.Top, Height = row1.Height };
            row1.Dock = DockStyle.Fill; toolbar.Controls.Add(row1);
            Controls.Add(web); Controls.Add(strip); Controls.Add(toolbar);
            RefreshAccounts(); UpdateZoomControl(); ConfigureRefresh();
            if (offlineUi)
            {
                importToken.Enabled = false; exportToken.Enabled = false; pastePhone.Enabled = false;
                resolutionAuto.Enabled = resolution720.Enabled = resolution1080.Enabled = false;
                orientationMenu.Enabled = resolutionMenu.Enabled = false;
                refresh.Enabled = keepalive.Enabled = false; refreshMenuItem.Enabled = keepaliveItem.Enabled = false;
                orientationMenu.Enabled = resolutionMenu.Enabled = pastePhone.Enabled = importToken.Enabled = exportToken.Enabled = bossHotkeyItem.Enabled = false;
            }
            refreshTimer.Tick += async delegate { await CheckBeforeRefresh(); };
            routeProbeTimer.Interval = 500; routeProbeTimer.Tick += async delegate { await ProbePhoneControls(); };
            saveTimer.Interval = 600; saveTimer.Tick += delegate { saveTimer.Stop(); SaveWindow(); };
            ResizeBegin += delegate { nativeSizing = false; };
            ResizeEnd += delegate
            {
                bool sizeChangedByDrag = nativeSizing;
                nativeSizing = false;
                if (closing || applyingOrientation) return;
                if (sizeChangedByDrag) sizes.SelectedIndex = 0;
                if (!app.IsTiled) SaveWindow();
                else if (sizeChangedByDrag) app.OnArrangedWindowResized(this);
            };
            Move += delegate
            {
                if (closing) return;
                if (!app.IsTiled) ScheduleSave();
                else if (!nativeSizing) app.OnArrangedWindowMoved(this);
            };
            FormClosing += delegate
            {
                // Stop background work first; never show a modal save warning while closing.
                refreshTimer.Stop(); routeProbeTimer.Stop(); saveTimer.Stop();
                savingWarning = true; SaveWindow();
            };
            FormClosed += OnWindowClosed;
            Activated += delegate { app.OnWindowActivated(this); clipboardForeground = true; ClipboardContextChanged(); };
            Deactivate += delegate { clipboardForeground = false; ClipboardContextChanged(); };
            VisibleChanged += delegate { if (!Visible) { clipboardForeground = false; ClipboardContextChanged(); } };
            if (!ShouldInitializeBrowser(offlineUi)) { status.Text = "离线布局验收模式；没有加载网站或云机。"; refresh.Enabled = false; keepalive.Enabled = false; }
            else Shown += async delegate { await InitializeBrowser(); };
            initialized = true;
        }
        protected override void OnResize(EventArgs e)
        {
            // Form construction, handle recreation and closing can all raise Resize.
            if (!initialized || closing || app == null) { base.OnResize(e); return; }
            bool minimized = WindowState == FormWindowState.Minimized;
            if (!minimized) lastNonMinimizedState = WindowState;
            if (minimized && Visible && !app.IsChangingWindowLayout) app.MinimizeToTray(this);
            base.OnResize(e);
        }
        internal void ExerciseOfflineTrayMenu()
        {
            if (!offlineUi) throw new InvalidOperationException();
            minimizeToTrayItem.PerformClick();
        }
        protected override void WndProc(ref Message m)
        {
            TrackNativeSizing(m.Msg);
            base.WndProc(ref m);
        }
        private void TrackNativeSizing(int message)
        {
            // Both gestures share the WinForms resize loop; only WM_SIZING marks a border drag.
            if (message == WmSizing) nativeSizing = true;
            else if (message == WmMoving) nativeSizing = false;
        }
        internal void ExerciseOfflineBorderSizing(Rectangle proposed, Action duringSizing)
        {
            if (!offlineUi || Visible) throw new InvalidOperationException();
            OnResizeBegin(EventArgs.Empty);
            TrackNativeSizing(WmSizing);
            Bounds = proposed;
            duringSizing();
            OnResizeEnd(EventArgs.Empty);
        }
        private static ToolStripButton Button(string text, string tip, Action action)
        {
            var button = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, ToolTipText = tip, AutoToolTip = false };
            button.Click += delegate { action(); }; return button;
        }
        internal void UpdateTileControl(bool tiled)
        {
            tile.Visible = false;
            tileMenu.Enabled = app.OpenWindowCount > 1 || tiled;
            tileMenu.Text = tiled ? "还原排列" : "排列";
            tile.ToolTipText = tiled ? "结束排列并恢复各窗口原位置和置顶状态" : "窗口侧边相接、顶部对齐；拖动任一窗口可整体移动，尺寸可单独调整";
            sizes.Enabled = true;
            MaximizeBox = WindowLayout.CanMaximizeWhileArranged(tiled);
        }
        internal void SetTopmostPreference(bool value)
        {
            account.Topmost = value;
            SetTopmostFromLayout(value);
            if (value) { BringToFront(); Activate(); }
            app.OnTopmostPreferenceChanged(this, value);
        }
        internal void SetTopmostFromLayout(bool value)
        {
            TopMost = value;
            pin.Checked = account.Topmost;
            pin.Text = "置顶"; // Checked state is drawn by the theme renderer.
            updating = true; pinMenuItem.Checked = account.Topmost; updating = false;
            pin.ToolTipText = account.Topmost ? "当前窗口保持在最上层；点击取消" : "将窗口保持在其他窗口上方";
        }

        internal void RefreshAccounts()
        {
            string selected = account.Id;
            updating = true; accounts.Items.Clear();
            foreach (Account a in app.Store.Config.Accounts) accounts.Items.Add(a);
            Account current = app.Store.Config.Accounts.FirstOrDefault(a => a.Id == selected) ?? account;
            accounts.SelectedItem = current;
            accountActions.ToolTipText = "当前账号 " + current.Name + "；点击切换或管理账号窗口";
            Text = account.Name + " · 联通云手机"; updating = false;
        }
        private void AddAccount()
        {
            if (offlineUi) { Tell("离线布局验收模式不允许创建或打开账号。"); return; }
            string name = TextPrompt.Ask(this, "新建账号", "账号名称（登录请使用官方短信登录）：", "账号 " + (app.Store.Config.Accounts.Count + 1), false);
            if (name == null) return;
            try
            {
                if (app.Store.Config.Accounts.Count >= 100) { Tell("最多支持 100 个账号。"); return; }
                string previousId = app.Store.Config.SelectedId;
                var added = new Account { Name = Storage.CleanName(name) }; app.Store.Config.Accounts.Add(added); app.Store.Config.SelectedId = added.Id;
                if (!app.SaveQuiet())
                {
                    app.Store.Config.Accounts.Remove(added); app.Store.Config.SelectedId = previousId;
                    Tell("无法保存新账号，请检查磁盘和权限。"); return;
                }
                app.RefreshNames(); accounts.SelectedItem = added;
            }
            catch (System.IO.InvalidDataException) { Tell("名称不能为空，限 40 个字符且不能含控制字符。"); }
        }
        private void RenameAccount()
        {
            if (offlineUi) { Tell("离线布局验收模式不允许修改账号。"); return; }
            string value = TextPrompt.Ask(this, "账号改名", "此窗口绑定账号的新名称：", account.Name, false); if (value == null) return;
            try { account.Name = Storage.CleanName(value); app.RefreshNames(); if (!app.SaveQuiet()) Tell("名称已更新，但未能写入磁盘。请检查权限后重试。"); }
            catch (System.IO.InvalidDataException) { Tell("名称不能为空，限 40 个字符且不能含控制字符。"); }
        }
        private void OpenSelected() { if (offlineUi) { Tell("离线布局验收模式不允许创建或打开账号。"); return; } var target = accounts.SelectedItem as Account; if (target != null) app.Open(target); }
        private void ApplyPreset()
        {
            int[] w = { 0, 360, 390, 430 }, h = { 0, 640, 760, 860 };
            int index = sizes.SelectedIndex;
            // Presets target the WebView viewport; add the current non-client and toolbar area to the outer window.
            int chromeW = Width - web.Width, chromeH = Height - web.Height;
            Size size = WindowLayout.Preset(w[index] + chromeW, h[index], chromeH, Screen.FromControl(this).WorkingArea);
            WindowState = FormWindowState.Normal; Size = size;
            Bounds = WindowLayout.Visible(Bounds, Screen.FromControl(this).WorkingArea);
            if (app.IsTiled) app.OnArrangedWindowResized(this); else SaveWindow();
        }
        private void SetOrientationSelection()
        {
            portraitOrientation.Checked = !account.Landscape;
            landscapeOrientation.Checked = account.Landscape;
            orientationMenu.Text = "显示方向: " + (account.Landscape ? "横屏" : "竖屏");
        }
        private async Task SetOrientation(bool landscape)
        {
            if (closing || !ready || !orientationMenu.Enabled || account.Landscape == landscape) return;
            if (loading) { SetStatus("请在网页加载完成后切换方向。"); return; }
            orientationMenu.Enabled = false;
            int current = generation;
            try
            {
                // No navigation may start in the gap between removing the old script and installing the new one.
                replacingOrientationScript = true;
                var core = web.CoreWebView2;
                core.RemoveScriptToExecuteOnDocumentCreated(orientationScriptId);
                orientationScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(LoadAdapter(landscape));
                if (closing || !ready) return;
                replacingOrientationScript = false;
                account.Landscape = landscape;
                SetOrientationSelection(); ApplyOrientationViewport(); ScheduleSave();
                if (reloadAfterOrientation) { ReloadPage(); return; }
                var result = await CallAdapter("setOrientation", new object[] { landscape });
                if (closing || !ready || current != generation) return;
                if (confirmedResolution >= 0) await ApplySavedResolution();
                if (current == generation) SetStatus(BoolOf(result, "ok")
                    ? "显示方向已通知官方页面；播放器触点映射需实机验收。"
                    : "显示方向已保存；播放器页面尚未确认方向切换。");
            }
            catch
            {
                if (replacingOrientationScript)
                {
                    ready = false; DisableCapabilities();
                    SetStatus("新页面方向脚本未就绪。请关闭并重新打开此账号窗口。");
                }
                else SetStatus("当前页面方向切换未完成。");
            }
            finally
            {
                replacingOrientationScript = reloadAfterOrientation = false;
                if (!closing) orientationMenu.Enabled = ready;
            }
        }
        private void ApplyOrientationViewport()
        {
            if (closing || app.IsTiled || WindowState == FormWindowState.Maximized) return;
            Rectangle work = Screen.FromControl(this).WorkingArea;
            int chromeWidth = Math.Max(0, Width - web.ClientSize.Width);
            int chromeHeight = Math.Max(0, Height - web.ClientSize.Height);
            Size maximumViewport = new Size(Math.Max(1, work.Width - chromeWidth), Math.Max(1, work.Height - chromeHeight));
            Size viewport = WindowLayout.OrientationViewport(web.ClientSize, maximumViewport, account.Landscape, account.RemoteResolution);
            Size targetViewport = WindowLayout.OrientationWindowViewport(viewport, web.ClientSize, account.Landscape);
            int targetViewportWidth = targetViewport.Width;
            int targetViewportHeight = targetViewport.Height;
            if (!account.Landscape && supportsRemoteResolution && account.RemoteResolution >= 0)
                targetViewportWidth = Math.Max(330 - chromeWidth, (int)Math.Round(targetViewportWidth * 0.9));
            Size target = new Size(targetViewportWidth + chromeWidth, targetViewportHeight + chromeHeight);
            applyingOrientation = true;
            try { WindowState = FormWindowState.Normal; Size = target; Bounds = WindowLayout.Visible(Bounds, work); }
            finally { applyingOrientation = false; }
        }
        private async Task ApplySavedResolution()
        {
            if (!supportsRemoteResolution || account.RemoteResolution < 0) return;
            await ApplyRemoteResolution(account.RemoteResolution);
        }
        private void UpdateZoomControl()
        {
            updating = true; string label = ((int)Math.Round(account.Zoom * 100)).ToString() + "%";
            if (!zoom.Items.Contains(label)) zoom.Items.Add(label); zoom.SelectedItem = label; updating = false;
        }
        private void ConfigureRefresh()
        {
            refreshTimer.Stop(); refreshTimer.Interval = Math.Max(1, Math.Min(1440, account.RefreshMinutes)) * 60000;
            if (account.AutoRefresh && supportsSafeRefresh && ready) refreshTimer.Start();
            refresh.Checked = account.AutoRefresh && supportsSafeRefresh;
            refreshMenuItem.Checked = account.AutoRefresh && supportsSafeRefresh;
            refreshMenuItem.Text = account.AutoRefresh && supportsSafeRefresh ? "定时刷新（开）" : "定时刷新（关）";
            refresh.Text = "定刷";
            refresh.ToolTipText = account.AutoRefresh && supportsSafeRefresh ? "定时刷新已开启（" + account.RefreshMinutes + " 分钟）；点击停止。" : "定时刷新已关闭或暂不可用；仅在站点确认云机已断开时可开启。";
        }
        private void StopRefresh()
        {
            account.AutoRefresh = false; refreshTimer.Stop(); refreshRunning = false; ConfigureRefresh(); ScheduleSave();
            SetStatus("定时刷新已停止。");
        }
        private async Task CheckBeforeRefresh()
        {
            if (closing || refreshRunning || !account.AutoRefresh || !ready || loading || !IsTrustedOrigin(web.Source == null ? null : web.Source.AbsoluteUri)) return;
            int currentGeneration = generation;
            Uri checkedPage = web.Source;
            if (!MayRefreshPage(checkedPage, checkedPage, currentGeneration, generation)) return;
            refreshRunning = true;
            try
            {
                var state = await CallAdapter("status", new object[0]);
                if (closing || !account.AutoRefresh || !ready || loading || !MayRefreshPage(checkedPage, web.Source, currentGeneration, generation)) return;
                object raw; var capabilities = state.TryGetValue("capabilities", out raw) ? raw as Dictionary<string, object> : null;
                supportsSafeRefresh = capabilities != null && BoolOf(capabilities, "safeRefresh");
                bool connectedKnown = state.TryGetValue("phoneConnected", out raw) && raw is bool;
                bool connected = connectedKnown && (bool)raw;
                // Unknown, failed, connected, or unverified status must never trigger a refresh.
                if (!BoolOf(state, "ok") || !supportsSafeRefresh || !connectedKnown || connected)
                {
                    phoneConnected = true; ConfigureRefresh(); SetStatus("定时刷新已跳过：无法核实手机已断开或站点安全刷新能力。"); return;
                }
                phoneConnected = false;
                ReloadPage();
            }
            finally { refreshRunning = false; if (!closing) ConfigureRefresh(); }
        }
        internal static bool MayRefreshPage(Uri before, Uri after, int beforeGeneration, int afterGeneration)
        {
            if (beforeGeneration != afterGeneration || before == null || after == null ||
                !before.IsAbsoluteUri || !after.IsAbsoluteUri || !IsTrustedOrigin(after.AbsoluteUri) ||
                !String.Equals(before.AbsoluteUri, after.AbsoluteUri, StringComparison.Ordinal)) return false;
            string fragment = after.Fragment;
            int query = fragment.IndexOf('?');
            return String.Equals(query < 0 ? fragment : fragment.Substring(0, query), "#/home", StringComparison.Ordinal);
        }
        private Task EditIntervals()
        {
            using (var dialog = new IntervalDialog(account.RefreshMinutes))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return Task.FromResult(0);
                account.RefreshMinutes = dialog.RefreshMinutes;
                ConfigureRefresh(); ScheduleSave();
            }
            return Task.FromResult(0);
        }
        private async Task InitializeBrowser()
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, app.Store.DataFolder(account), null);
                if (closing) return;
                CoreWebView2ControllerOptions options = null;
                if (account.StorageMode == "named")
                {
                    try { options = env.CreateCoreWebView2ControllerOptions(); options.ProfileName = app.Store.ProfileName(account); options.IsInPrivateModeEnabled = false; }
                    catch (NotImplementedException) { options = null; }
                    catch (COMException ex) { if (ex.HResult != unchecked((int)0x80004002) && ex.HResult != unchecked((int)0x80004001)) throw; options = null; }
                    if (options == null)
                    {
                        // An unsupported runtime falls back before any page is loaded. Once chosen, keep the path stable.
                        account.StorageMode = "isolated";
                        if (!app.SaveQuiet()) throw new IOException();
                        env = await CoreWebView2Environment.CreateAsync(null, app.Store.DataFolder(account), null);
                    }
                }
                if (closing) return;
                if (options != null) await web.EnsureCoreWebView2Async(env, options); else await web.EnsureCoreWebView2Async(env);
                if (closing) return;
                CoreWebView2 core = web.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = true;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = true;
                core.Settings.IsZoomControlEnabled = true;
                core.Settings.UserAgent = "Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36";
                core.NavigationStarting += OnNavigationStarting;
                core.NavigationCompleted += async delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
                {
                    if (closing || e.NavigationId != activeNavigationId) return;
                    loading = false;
                    if (!e.IsSuccess) { SetStatus("网页加载失败（" + e.WebErrorStatus.ToString() + "），可点击刷新重试。"); return; }
                    if (IsTrustedOrigin(core.Source)) { resolutionRestorePending = true; StartRouteProbes(); await ProbeAdapter(false); } else SetStatus("外部 HTTPS 页面：原生适配功能已禁用。");
                };
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e)
                {
                    e.Handled = true; Uri target;
                    if (Uri.TryCreate(e.Uri, UriKind.Absolute, out target) && IsTrustedOrigin(target.AbsoluteUri)) core.Navigate(target.AbsoluteUri);
                    else SetStatus("已阻止非官方站点弹出窗口。");
                };
                core.PermissionRequested += async delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
                {
                    e.State = CoreWebView2PermissionState.Deny;
                    try { e.SavesInProfile = false; }
                    catch (NotImplementedException) { return; } // Never grant a permission an older Runtime might persist.
                    if (closing || !ready || !IsTrustedOrigin(e.Uri) || !e.IsUserInitiated ||
                        (e.PermissionKind != CoreWebView2PermissionKind.Microphone && e.PermissionKind != CoreWebView2PermissionKind.Camera)) return;
                    string device = e.PermissionKind == CoreWebView2PermissionKind.Microphone ? "麦克风" : "摄像头";
                    int requestedGeneration = generation;
                    using (var deferral = e.GetDeferral())
                    {
                        // Let the WebView callback return before entering the modal WinForms message loop.
                        await Task.Yield();
                        if (!closing && ready && requestedGeneration == generation &&
                            MessageBox.Show(this, "官方页面请求使用" + device + "，是否允许本次请求？", "站点权限", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes &&
                            !closing && ready && requestedGeneration == generation) e.State = CoreWebView2PermissionState.Allow;
                    }
                };
                core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; SetStatus("客户端不接收网页下载，请通过官方渠道获取文件。"); };
                core.WebMessageReceived += OnWebMessage;
                core.SourceChanged += async delegate
                {
                    if (closing || loading) return;
                    // Hash/query changes can switch phones without a new document.
                    generation++; CancelPending(); DisableClipboardCapabilities();
                    if (!IsTrustedOrigin(core.Source)) return;
                    resolutionRestorePending = true; StartRouteProbes();
                    await ProbeAdapter(false);
                };
                core.ProcessFailed += delegate(object sender, CoreWebView2ProcessFailedEventArgs e)
                {
                    if (closing) return;
                    if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) { SetStatus("网页暂时无响应，正在等待恢复…"); return; }
                    generation++; DisableCapabilities(); CancelPending();
                    bool renderer = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited;
                    if (renderer && renderRecoveries < 3)
                    {
                        renderRecoveries++;
                        SetStatus("网页进程意外退出，正在自动重新载入（第 " + renderRecoveries + " 次）…");
                        try { core.Reload(); return; } catch { }
                    }
                    ready = orientationMenu.Enabled = false; refreshTimer.Stop();
                    SetStatus("网页进程已退出。请关闭此账号窗口后重新打开，登录数据会保留。");
                };
                core.ServerCertificateErrorDetected += delegate(object sender, CoreWebView2ServerCertificateErrorDetectedEventArgs e) { e.Action = CoreWebView2ServerCertificateErrorAction.Cancel; SetStatus("站点证书校验失败，已停止连接。"); };
                // Old versions may have persisted consent. Reset only these two decisions in this account's profile.
                // Optional cleanup: older runtimes lack the Profile API and must not fail initialization.
                try
                {
                    await core.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Camera, Home, CoreWebView2PermissionState.Default);
                    if (closing) return;
                    await core.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Microphone, Home, CoreWebView2PermissionState.Default);
                }
                catch (NotImplementedException) { }
                catch (InvalidCastException) { }
                catch (COMException) { }
                if (closing) return;
                orientationScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(LoadAdapter(account.Landscape));
                if (closing) return;
                web.ZoomFactor = account.Zoom;
                web.ZoomFactorChanged += delegate { if (ready) { account.Zoom = web.ZoomFactor; UpdateZoomControl(); ScheduleSave(); } };
                ready = orientationMenu.Enabled = true; ConfigureRefresh(); ApplyOrientationViewport(); SetOrientationSelection(); NavigateHome();
            }
            catch
            {
                if (closing) return;
                ready = false; DisableCapabilities(); SetStatus("浏览器初始化失败：请检查 WebView2 Runtime、数据目录权限和可用空间。");
                Tell("无法初始化 WebView2。请安装或修复 Microsoft Edge WebView2 Runtime（x64），并检查 LocalAppData 写入权限。\n已有登录数据会保留；修复后重新打开客户端。");
            }
        }
        internal static bool ShouldInitializeBrowser(bool offlineUi) { return !offlineUi; }
        internal static bool IsTrustedOrigin(string value)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("uphone.wo-adv.cn", StringComparison.OrdinalIgnoreCase) && uri.Port == 443 && String.IsNullOrEmpty(uri.UserInfo);
        }
        internal static string LoadAdapter() { return LoadAdapter(false); }
        internal static string LoadAdapter(bool landscape)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("UnicomPhoneClient.site-adapter.js"))
            using (var reader = new StreamReader(stream))
            {
                string script = reader.ReadToEnd();
                return "(function(){'use strict';if(window.top!==window||location.origin!=='https://uphone.wo-adv.cn')return;\n" +
                    "window.__ucClientOrientationDefault=" + (landscape ? "'landscape'" : "'portrait'") + ";\n" + script + "\n})();";
            }
        }
        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Uri uri;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) || !IsTrustedOrigin(e.Uri))
            { e.Cancel = true; SetStatus("已阻止非官方站点或不安全导航。"); return; }
            if (closing || !ready || replacingOrientationScript)
            {
                e.Cancel = true;
                if (replacingOrientationScript) SetStatus("正在切换方向，请稍后重试导航。");
                return;
            }
            activeNavigationId = e.NavigationId;
            generation++; loading = true; DisableCapabilities();
            CancelPending();
            SetStatus(IsTrustedOrigin(e.Uri) ? "正在加载官方 WAP 页…" : "正在加载外部 HTTPS 页面，原生适配已禁用…");
        }
        private void CancelPending()
        {
            // A continuation may remove its own entry or start another call synchronously.
            var canceled = pending.Values.ToArray();
            pending.Clear();
            foreach (var item in canceled) item.TrySetCanceled();
        }
        private void DisableCapabilities()
        {
            DisableClipboardCapabilities();
            supportsKeepalive = supportsImport = supportsExport = supportsRemoteResolution = false;
            keepalive.Enabled = false; keepalive.Checked = false;
            foreach (ToolStripMenuItem item in resolutionMenu.DropDownItems) item.Enabled = false;
        }
        private bool enteringMyCloudPhone;
        private async Task EnterMyCloudPhone()
        {
            if (closing || enteringMyCloudPhone) return;
            const string manual = "请在官方首页登录后，点右上角手机图标，选择自己的设备，再在详情中点“进入云机”。";
            if (offlineUi || !ready || loading || !IsTrustedOrigin(web.CoreWebView2.Source)) { Tell(manual); return; }
            // Click only the verified home controls; PRE_CREATE devices must never be entered here.
            const string step = @"(function(stage){
                if (window !== top || location.origin !== 'https://uphone.wo-adv.cn' || !['/cloudphone','/cloudphone/'].includes(location.pathname) || location.hash.split('?')[0] !== '#/home') return 0;
                const all = (root, sel) => Array.from(root.querySelectorAll(sel));
                const shown = el => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && el.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}) && el.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)); };
                const homes = all(document,'.home-screen'); if (homes.length !== 1) return 0;
                const home = homes[0], sheets = all(home,'.home-phone-sheet[role=dialog]');
                if (sheets.length) {
                    if (sheets.length !== 1) return 0;
                    const s = sheets[0], status = s.querySelector('.home-phone-sheet__status'), b = s.querySelector('.home-phone-sheet__enter');
                    if (!status || status.innerText.trim() !== '运行中' || !b || b.innerText.trim() !== '进入云机' || b.disabled || b.matches(':disabled,[disabled],[aria-disabled=true]') || !shown(b)) return 0;
                    b.click(); return 3;
                }
                const phones = all(home,'.bubble.child-bubble.cloud-phone-bubble');
                if (phones.length) {
                    if (stage > 1 || phones.length !== 1 || !shown(phones[0])) return 0;
                    phones[0].click(); return 2;
                }
                const chip = home.querySelector('#home3-guide-phone.cloud-phone-chip:not(.cloud-phone-chip--empty)[data-testid=cph_account]');
                if (stage !== 0 || !chip || !shown(chip)) return 0;
                chip.click(); return 1;
            })";
            enteringMyCloudPhone = true;
            int page = generation, stage = 0;
            try
            {
                while (!closing && ready && !loading && generation == page)
                {
                    string result = await web.CoreWebView2.ExecuteScriptAsync(step + "(" + stage + ")");
                    if (result == "3") return;
                    if (result == "1" && stage == 0) stage = 1;
                    else if (result == "2" && stage < 2) stage = 2;
                    else break;
                }
            }
            catch (Exception) { /* Site unavailable or changed: leave it to the user. */ }
            finally { enteringMyCloudPhone = false; }
            if (!closing) Tell(manual);
        }
        // Optional local panel: point UP_LOCAL_PANEL at your own address (comma separated for fallbacks).
        // Nothing is contacted unless this is set; the cloud phone itself never depends on it.
        private static readonly string[] LocalCloudPhonePanels = (Environment.GetEnvironmentVariable("UP_LOCAL_PANEL") ?? "")
            .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim())
            .Where(item => item.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || item.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        private static string LocalCloudPhoneExe { get { return Environment.GetEnvironmentVariable("UP_LOCAL_PANEL_EXE"); } }
        private async void OpenLocalCloudPhone()
        {
            string exe = LocalCloudPhoneExe;
            if (!String.IsNullOrEmpty(exe))
            {
                try
                {
                    if (File.Exists(exe))
                    {
                        using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })) { }
                        SetStatus("已启动本地云手机客户端。");
                        return;
                    }
                }
                catch (Exception) { /* fall back to the configured panel */ }
            }
            if (LocalCloudPhonePanels.Length == 0)
            {
                Tell("未配置本地云手机面板。要使用此入口，请先设置环境变量 UP_LOCAL_PANEL（地址）或 UP_LOCAL_PANEL_EXE（程序路径）；不影响联通云机功能。");
                return;
            }
            string target = null;
            SetStatus("正在探测本地云手机面板…");
            foreach (string url in LocalCloudPhonePanels)
            {
                try
                {
                    var req = System.Net.WebRequest.CreateHttp(url); req.Method = "HEAD"; req.Timeout = 1500;
                    using (var resp = await Task.Run(() => { try { return (System.Net.HttpWebResponse)req.GetResponse(); } catch (System.Net.WebException e) { return e.Response as System.Net.HttpWebResponse; } }))
                        if (resp != null) { target = url; break; }
                }
                catch (Exception) { }
            }
            if (target == null) target = LocalCloudPhonePanels[0];
            try {
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true })) { }
                SetStatus("已打开本地云手机面板：" + target);
            }
            catch (Exception) { SetStatus("本地云手机面板打开失败：" + target); }
        }
        private void NavigateHome() { if (ready) web.CoreWebView2.Navigate(Home); else SetStatus("浏览器尚未就绪。"); }
        private void ReloadPage()
        {
            if (replacingOrientationScript) { reloadAfterOrientation = true; return; }
            if (ready) web.CoreWebView2.Reload(); else SetStatus("浏览器尚未就绪，请修复 Runtime 后重新打开窗口。");
        }
        private async Task<Dictionary<string, object>> CallAdapter(string method, object[] args)
        {
            if (!ready || closing || loading || !IsTrustedOrigin(web.CoreWebView2.Source)) return Failure("站点未就绪");
            // The host only invokes a fixed method allowlist, never arbitrary page-supplied commands.
            if (offlineUi) return Failure("离线布局验收模式未加载网站。");
            bool clipboard = method == "pasteText" || method == "setClipboardActive" || method == "takeClipboardText" || method == "openClipRoom";
            if (!clipboard && method != "status" && method != "setOrientation" && method != "importToken" && method != "getToken" && method != "setKeepalive" && method != "setResolution" && method != "getResolution") return Failure("不支持");
            bool disarming = method == "setClipboardActive" && args.Length == 1 && Object.Equals(args[0], false);
            string source = web.CoreWebView2.Source;
            if (clipboard && !disarming && (!IsClipboardPhonePage(source) || !IsClipboardForeground())) return Failure("当前云机未在前台");
            if (method == "openClipRoom" && (!IsClipboardPhonePage(source) || !IsClipboardForeground())) return Failure("当前云机未在前台");
            string id = Guid.NewGuid().ToString("N"); int currentGeneration = generation;
            string guard = "";
            if (clipboard)
            {
                clipboardRequests[id] = source;
                guard = "if(location.href!==" + Storage.Json.Serialize(source) + (method == "pasteText" || method == "openClipRoom" ? "||!document.hasFocus()" : "") + "){send({ok:false});return;}";
            }
            var tcs = new TaskCompletionSource<Dictionary<string, object>>(); pending[id] = tcs;
            string script = "(function(){'use strict';if(window.top!==window||location.origin!=='https://uphone.wo-adv.cn')return;var id=" + Storage.Json.Serialize(id) + ",a=window.__ucClient;var send=function(r){if(location.origin==='https://uphone.wo-adv.cn')window.chrome.webview.postMessage({type:'uc-result',id:id,result:r});};" + guard + "try{if(!a||typeof a[" + Storage.Json.Serialize(method) + "]!=='function'){send({ok:false,unsupported:true});return;}Promise.resolve(a[" + Storage.Json.Serialize(method) + "].apply(a," + Storage.Json.Serialize(args) + ")).then(send,function(){send({ok:false});});}catch(e){send({ok:false});}})();";
            var timeout = new System.Threading.CancellationTokenSource();
            try
            {
                await web.CoreWebView2.ExecuteScriptAsync(script);
                Task completed = await Task.WhenAny(tcs.Task, Task.Delay(12000, timeout.Token));
                if (completed != tcs.Task || currentGeneration != generation || closing) return Failure("超时或页面已变更");
                return await tcs.Task;
            }
            catch { return Failure("调用失败"); }
            finally { timeout.Cancel(); timeout.Dispose(); pending.Remove(id); if (clipboard) clipboardRequests.Remove(id); }
        }
        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (closing || !ready || !IsTrustedOrigin(e.Source) || !IsTrustedOrigin(web.CoreWebView2.Source)) return;
            try
            {
                string json = e.WebMessageAsJson; if (json == null || json.Length > ClipboardLimit * 6 + 1024) return;
                var envelope = Storage.Json.DeserializeObject(json) as Dictionary<string, object>;
                string type = TextOf(envelope, "type");
                if (type == "uc-clipboard-ready" || type == "uc-clipboard-paste")
                {
                    if (!IsClipboardForeground() || !String.Equals(e.Source, ClipboardPage(), StringComparison.Ordinal)) return;
                    if (type == "uc-clipboard-ready" && envelope.Count == 1 && WantsClipboardCopy())
                    {
                        clipboardNotice = true; DrainClipboardNotices();
                    }
                    else if (type == "uc-clipboard-paste" && envelope.Count == 2 && envelope.ContainsKey("ok") && supportsPaste)
                        SetStatus(BoolOf(envelope, "ok") ? "播放器 Ctrl+V：文本已交给官方通道。" : "播放器粘贴未完成；可用剪贴板菜单重试。");
                    return;
                }
                if (type != "uc-result") return;
                string id = TextOf(envelope, "id"); TaskCompletionSource<Dictionary<string, object>> tcs;
                object raw; if (id == null || !pending.TryGetValue(id, out tcs) || !envelope.TryGetValue("result", out raw)) return;
                string expected;
                if (clipboardRequests.TryGetValue(id, out expected) && (!String.Equals(expected, e.Source, StringComparison.Ordinal) || !String.Equals(expected, web.CoreWebView2.Source, StringComparison.Ordinal))) return;
                var result = raw as Dictionary<string, object>; if (result != null) tcs.TrySetResult(result); else tcs.TrySetResult(Failure("响应无效"));
            }
            catch { /* Never emit raw web messages, URLs or tokens to logs. */ }
        }
        private void StartRouteProbes()
        {
            routeProbeTimer.Stop(); routeProbeAttempts = 0;
            if (ClipboardPage() != null) routeProbeTimer.Start();
        }
        private async Task ProbePhoneControls()
        {
            routeProbeTimer.Stop(); // At most one timer probe in flight; never poll the clipboard.
            if (ClipboardPage() == null) return;
            int current = generation; routeProbeAttempts++;
            await ProbeAdapter(false);
            if (!closing && current == generation && ClipboardPage() != null && routeProbeAttempts < 12 &&
                (!supportsRemoteResolution || !supportsPaste || !supportsCopy)) routeProbeTimer.Start();
        }
        private string RoutePath()
        {
            if (!ready || web.Source == null) return "";
            string fragment = web.Source.Fragment ?? "";
            if (!fragment.StartsWith("#/", StringComparison.Ordinal)) return "";
            int query = fragment.IndexOf('?');
            return (query >= 0 ? fragment.Substring(1, query - 1) : fragment.Substring(1));
        }
        private async Task ProbeAdapter(bool show)
        {
            if (closing) return;
            int current = generation, version = ++probeVersion; string source = ClipboardPage();
            var result = await CallAdapter("status", new object[0]);
            if (closing || current != generation || version != probeVersion || !String.Equals(source, ClipboardPage(), StringComparison.Ordinal)) return;
            object value; var caps = result.TryGetValue("capabilities", out value) ? value as Dictionary<string, object> : null;
            supportsKeepalive = caps != null && BoolOf(caps, "keepalive"); supportsImport = caps != null && BoolOf(caps, "tokenImport");
            supportsExport = caps != null && BoolOf(caps, "tokenExport");
            bool onPhone = source != null && BoolOf(result, "ok");
            clipboardCapabilityPage = onPhone ? source : null;
            bool canCopy = onPhone && BoolOf(caps, "takeClipboardText");
            pastePhone.Enabled = supportsPaste = onPhone && BoolOf(caps, "pasteText");
            copyPhone.Enabled = copyPhone.Checked || canCopy;
            if (supportsCopy != canCopy) { supportsCopy = canCopy; ClipboardContextChanged(); }
            supportsSafeRefresh = caps != null && BoolOf(caps, "safeRefresh");
            if (!supportsSafeRefresh && account.AutoRefresh)
            {
                account.AutoRefresh = false;
                refreshTimer.Stop();
                ScheduleSave();
            }
            supportsRemoteResolution = caps != null && BoolOf(caps, "remoteResolution");
            foreach (ToolStripMenuItem item in resolutionMenu.DropDownItems) item.Enabled = supportsRemoteResolution;
            await UpdateRemoteResolutionLabel();
            if (supportsRemoteResolution && resolutionRestorePending)
            {
                resolutionRestorePending = false;
                if (account.RemoteResolution >= 0)
                {
                    object raw; string selected = result.TryGetValue("selectedResolution", out raw) ? raw as string : null;
                    string desired = account.RemoteResolution == 0 ? "自适应屏幕" : account.RemoteResolution == 1280 ? "720x1280" : "1080x1920";
                    if (!String.Equals(selected, desired, StringComparison.Ordinal)) await ApplyRemoteResolution(account.RemoteResolution);
                }
            }
            object connectedValue; phoneConnected = !result.TryGetValue("phoneConnected", out connectedValue) || !(connectedValue is bool) || (bool)connectedValue;
            object keepaliveValue; bool pageKeepalive = result.TryGetValue("keepaliveEnabled", out keepaliveValue) && keepaliveValue is bool && (bool)keepaliveValue;
            keepalive.Enabled = supportsKeepalive; keepalive.Checked = supportsKeepalive && pageKeepalive;
            keepaliveItem.Enabled = supportsKeepalive; updating = true; keepaliveItem.Checked = supportsKeepalive && pageKeepalive; updating = false;
            if (supportsKeepalive && account.Keepalive != pageKeepalive)
            {
                account.Keepalive = pageKeepalive;
                ScheduleSave();
            }
            ConfigureRefresh();
            string description = "官方 WAP 页已加载；" + (supportsImport || supportsExport || supportsKeepalive || supportsPaste ? "站点适配器就绪。" : "扩展操作暂不支持，请使用官方短信登录。");
            SetStatus(description);
            if (account.Keepalive && supportsKeepalive) await ApplyKeepalive();
            if (show)
            {
                string details = description + "\nToken 导入：" + State(supportsImport) + "\nToken 导出：" + State(supportsExport) + "\n站点保活：" + State(supportsKeepalive) + "\n官方通道 · 电脑到云机：" + State(supportsPaste) + "\n官方通道 · 云机到电脑：" + State(supportsCopy) + (copyPhone.Checked ? "（本窗口已开启，仅前台接收）" : "（本窗口未开启）") + "\n临时剪贴房间是手动兜底，不会自动上传或同步。";
                string diagnostic = TextOf(result, "clipboardDiagnostic");
                if (diagnostic != null && diagnostic.Length > 0 && diagnostic.Length <= 200 && diagnostic.All(c =>
                    (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || "_.:;=,-".IndexOf(c) >= 0))
                    details += "\n剪贴通道诊断：" + diagnostic;
                object navigationDiagnostic; if (result.TryGetValue("navigationArea", out navigationDiagnostic)) details += "\n导航键/底边诊断：" + Storage.Json.Serialize(navigationDiagnostic);
#if ORIENTATION_DIAGNOSTIC
                details += "\n\n方向诊断：" + DiagnosticValue(result, "orientation") + "\n视口：" + DiagnosticValue(result, "viewport") + "\n播放器：" + DiagnosticValue(result, "playerView") + "\n导航区域：" + DiagnosticValue(result, "navigationArea");
#endif
                Tell(details);
            }
        }
        private void SetRemoteResolutionSelection(int value, bool applied)
        {
            resolutionAuto.Checked = applied && value == 0;
            resolution720.Checked = applied && value == 1280;
            resolution1080.Checked = applied && value == 1920;
            string label = value == 0 ? "自适应屏幕" : value == 1280 ? "720×1280" : value == 1920 ? "1080×1920" : "未设置";
            resolutionMenu.Text = applied ? "云机分辨率: " + label : label == "未设置" ? "云机分辨率" : "上次选择: " + label;
        }
        private Task UpdateRemoteResolutionLabel()
        {
            SetRemoteResolutionSelection(account.RemoteResolution, false);
            return Task.FromResult(0);
        }
        private async Task ApplyRemoteResolution(int height)
        {
            if (!supportsRemoteResolution) { SetStatus("请先打开正在播放的云机页面。窗口尺寸不等于云机分辨率。"); return; }
            var result = await CallAdapter("setResolution", new object[] { height });
            if (closing) return;
            if (!BoolOf(result, "ok")) { SetRemoteResolutionSelection(account.RemoteResolution, false); SetStatus("云机分辨率未应用：" + (TextOf(result, "message") ?? "官方分辨率控件不可用。")); return; }
            account.RemoteResolution = height;
            confirmedResolution = height;
            SetRemoteResolutionSelection(height, true);
            ApplyOrientationViewport();
            ScheduleSave();
            object value; string selected = result.TryGetValue("selected", out value) ? value as string : null;
            SetStatus("已通过官方播放器分辨率选项切换为 " + (selected ?? "所选档位") + "。设备仍按播放器画面尺寸映射窗口。");
        }
        private static string State(bool supported) { return supported ? "已支持" : "未支持"; }
        private async Task ToggleKeepalive()
        {
            if (!supportsKeepalive) { Tell("当前页面未提供可安全调用的保活控制，保活不可用。页面自带信令心跳由播放器自行管理。"); return; }
            account.Keepalive = !account.Keepalive; await ApplyKeepalive(); ScheduleSave();
        }
        private async Task ApplyKeepalive()
        {
            bool desired = account.Keepalive; var response = await CallAdapter("setKeepalive", new object[] { desired });
            if (closing) return;
            if (BoolOf(response, "ok")) { keepalive.Checked = desired; SetStatus(desired ? "站点保活已启用。" : "站点保活已关闭。"); }
            else if (BoolOf(response, "unsupported"))
            {
                account.Keepalive = false; keepalive.Checked = false;
                updating = true; keepaliveItem.Checked = false; updating = false;
                ScheduleSave(); SetStatus("站点保活不可用：当前页面适配器不支持。");
            }
            else
            {
                // Transient failure (timeout / page changed): keep the saved preference, retry on next probe.
                keepalive.Checked = false;
                updating = true; keepaliveItem.Checked = false; updating = false;
                SetStatus("站点保活暂未生效（页面切换或超时），稍后自动重试。");
            }
        }
        private void ShowImport()
        {
            if (!supportsImport) { Tell("当前适配器未支持或尚未核验 Token 导入。请使用官方短信登录；没有执行导入。"); return; }
            if (MessageBox.Show(this, "站点适配器已报告 Token 导入能力。导入后是否以官方页面实际登录状态为准。确认继续？", "Token 导入", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            using (var dialog = new TokenDialog(app.Store, account, false, null))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) { string token = dialog.NormalizedToken; dialog.Dispose(); ImportToken(token); }
            }
        }
        private async void ImportToken(string token)
        {
            try { await ImportTokenCore(token); }
            catch { if (!closing) SetStatus("Token 导入过程出现异常，未确认写入；请以官方页面登录状态为准。"); }
        }
        private async Task ImportTokenCore(string token)
        {
            var response = await CallAdapter("importToken", new object[] { token }); if (closing) return;
            if (!BoolOf(response, "ok"))
            {
                string code = TextOf(response, "code");
                string message = code == "invalid_token" ? "Token 格式不符合 JWT 结构，未改动现有登录状态。请确认粘贴完整的三段式 JWT，或使用包含 token/access_token 字段的 JSON。"
                    : "导入未完成，页面存储未确认更新。请检查站点是否仍在登录页，并以官方页面登录结果为准。";
                Tell(message);
                return;
            }
            try { app.Store.SaveToken(account, token); ReloadPage(); SetStatus("Token 已写入官方 baseInfo 本地状态并加密缓存，正在重新载入。请核对页面是否已登录；服务端可能仍要求重新验证。"); }
            catch { ReloadPage(); SetStatus("Token 已写入官方 baseInfo 本地状态，但 DPAPI 副本保存失败。正在重新载入，实际登录状态以官方页面为准。"); }
        }
        private async Task ExportToken()
        {
            if (!supportsExport) { Tell("当前适配器未支持或尚未核验 Token 导出。没有读取、猜测或导出页面存储。"); return; }
            var response = await CallAdapter("getToken", new object[0]); if (closing) return;
            string token = TextOf(response, "token");
            if (!BoolOf(response, "ok") || String.IsNullOrWhiteSpace(token) || token.Length > 32768) { Tell("无法获取有效 Token。请先在官方页面登录，或等待适配器支持。"); return; }
            using (var dialog = new TokenDialog(app.Store, account, true, token)) dialog.ShowDialog(this);
        }
        internal static bool IsClipboardPhonePage(string source)
        {
            if (!IsTrustedOrigin(source)) return false;
            var uri = new Uri(source, UriKind.Absolute);
            if (uri.AbsolutePath != "/cloudphone/" && uri.AbsolutePath != "/cloudphone") return false;
            string fragment = uri.Fragment; int query = fragment.IndexOf('?');
            return String.Equals(query < 0 ? fragment : fragment.Substring(0, query), "#/phone", StringComparison.Ordinal);
        }
        internal static bool ValidClipboardText(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length > ClipboardLimit || text.IndexOf('\0') >= 0) return false;
            for (int i = 0; i < text.Length; i++)
                if (Char.IsSurrogate(text[i]) && (!Char.IsHighSurrogate(text[i]) || ++i == text.Length || !Char.IsLowSurrogate(text[i]))) return false;
            return true;
        }
        private string ClipboardPage()
        {
            if (offlineUi || closing || !ready || loading || web == null || web.CoreWebView2 == null) return null;
            string s = web.CoreWebView2.Source;
            return IsClipboardPhonePage(s) ? s : null;
        }
        private bool IsClipboardForeground()
        {
            return !closing && !offlineUi && clipboardForeground && IsHandleCreated && Visible && WindowState != FormWindowState.Minimized && GetForegroundWindow() == Handle;
        }
        private bool CurrentClipboardPage(string page)
        {
            return page != null && page == clipboardCapabilityPage && page == ClipboardPage() && IsClipboardForeground();
        }
        private bool WantsClipboardCopy()
        {
            return copyPhone.Checked && supportsCopy && CurrentClipboardPage(clipboardCapabilityPage) && web.ContainsFocus;
        }
        private void DisableClipboardCapabilities()
        {
            clipboardCapabilityPage = null;
            pastePhone.Enabled = supportsPaste = supportsCopy = false;
            copyPhone.Enabled = copyPhone.Checked; // The user can still turn off their window preference.
            ClipboardContextChanged();
        }
        private void ClipboardContextChanged()
        {
            clipboardEpoch++; clipboardActive = clipboardNotice = false;
            if (closing || (!clipboardMayBeArmed && !WantsClipboardCopy())) return;
            clipboardDirty = true; SyncClipboardSubscription();
        }
        // Serialize transitions. Even a quick blur/refocus must discard the old subscription and its pending value first.
        private async void SyncClipboardSubscription()
        {
            if (clipboardSyncing) return;
            clipboardSyncing = true;
            try
            {
                while (!closing && clipboardDirty)
                {
                    clipboardDirty = false; int epoch = clipboardEpoch;
                    if (clipboardMayBeArmed)
                    {
                        if (!loading && ready && IsTrustedOrigin(web.CoreWebView2.Source))
                        {
                            var off = await CallAdapter("setClipboardActive", new object[] { false });
                            if (!BoolOf(off, "ok")) { if (epoch == clipboardEpoch) SetStatus("官方剪贴通道未确认停用；已停止接收。"); continue; }
                        }
                        clipboardMayBeArmed = false;
                    }
                    if (epoch != clipboardEpoch || !WantsClipboardCopy()) continue;
                    clipboardMayBeArmed = true;
                    var on = await CallAdapter("setClipboardActive", new object[] { true });
                    if (epoch != clipboardEpoch || !WantsClipboardCopy()) continue;
                    clipboardActive = BoolOf(on, "ok") && (!on.ContainsKey("takeClipboardText") || BoolOf(on, "takeClipboardText"));
                    SetStatus(clipboardActive ? "官方通道已连接：仅此前台窗口可复制到电脑。" : "官方复制通道未就绪；可重新开启，或手动使用临时剪贴房间。");
                    if (clipboardActive) DrainClipboardNotices();
                }
            }
            finally { clipboardSyncing = false; }
        }
        private async void DrainClipboardNotices()
        {
            if (clipboardTaking) return;
            clipboardTaking = true;
            try
            {
                while (clipboardNotice && clipboardActive && WantsClipboardCopy())
                {
                    int epoch = clipboardEpoch; clipboardNotice = false;
                    var result = await CallAdapter("takeClipboardText", new object[0]);
                    if (epoch != clipboardEpoch || !clipboardActive || !WantsClipboardCopy()) continue;
                    string text = TextOf(result, "text");
                    if (!BoolOf(result, "ok") || !ValidClipboardText(text)) { SetStatus("官方通道未返回有效纯文本，电脑剪贴板未改动。"); continue; }
                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (epoch != clipboardEpoch || !clipboardActive || !WantsClipboardCopy() || clipboardNotice) break;
                        try
                        {
                            var data = new DataObject(); data.SetData(DataFormats.UnicodeText, false, text);
                            // No hidden WinForms retry loop: recheck foreground/epoch before each write.
                            Clipboard.SetDataObject(data, true, 0, 0);
                            SetStatus("官方通道：云机文本已复制到电脑。"); break;
                        }
                        catch (ExternalException) { if (attempt == 2) { SetStatus("电脑剪贴板被占用，请在云机重新复制。"); break; } }
                        catch (System.Threading.ThreadStateException) { SetStatus("电脑剪贴板不可用。"); break; }
                        await Task.Delay(40);
                    }
                }
            }
            finally { clipboardTaking = false; }
        }
        // The host reads only on this explicit menu command. Ctrl+V is handled exactly once by the adapter's trusted paste event.
        private async Task PasteIntoPhone()
        {
            string page = clipboardCapabilityPage; int current = generation;
            if (!supportsPaste || !CurrentClipboardPage(page)) { SetStatus("请先打开前台云机播放器；也可手动使用临时剪贴房间。"); return; }
            await Task.Yield(); // Let the ToolStrip dismiss its popup before focusing the player.
            if (current != generation || !supportsPaste || !CurrentClipboardPage(page)) return;
            web.Focus(); await Task.Yield();
            if (current != generation || !CurrentClipboardPage(page) || !web.ContainsFocus) return;
            int epoch = clipboardEpoch;
            // A disconnected/replaced player can leave its old toolbar capability visible until the next probe.
            var state = await CallAdapter("status", new object[0]); object caps;
            if (epoch != clipboardEpoch || current != generation || !CurrentClipboardPage(page)) return;
            if (!BoolOf(state, "ok") || !state.TryGetValue("capabilities", out caps) || !BoolOf(caps as Dictionary<string, object>, "pasteText"))
            { SetStatus("官方播放器未就绪，未读取电脑剪贴板。"); return; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (epoch != clipboardEpoch || current != generation || !supportsPaste || !CurrentClipboardPage(page) || !web.ContainsFocus) return;
                string text = null;
                try { text = Clipboard.GetText(TextDataFormat.UnicodeText); }
                catch (ExternalException) { if (attempt == 2) { SetStatus("电脑剪贴板被占用，请重试。"); return; } }
                catch (System.Threading.ThreadStateException) { SetStatus("电脑剪贴板不可用。"); return; }
                if (text == null) { await Task.Delay(40); continue; }
                if (!ValidClipboardText(text)) { SetStatus("未发送：需要非空纯文本，最多 32768 个 UTF-16 单元。"); return; }
                if (epoch != clipboardEpoch || current != generation || !supportsPaste || !CurrentClipboardPage(page)) return;
                var result = await CallAdapter("pasteText", new object[] { text });
                if (epoch == clipboardEpoch && current == generation && CurrentClipboardPage(page))
                    SetStatus(!BoolOf(result, "ok") ? "官方通道未确认粘贴；可手动使用临时剪贴房间。"
                        : (result.ContainsKey("sent") && !BoolOf(result, "sent")) ? "与云机当前剪贴内容相同，未重复发送。"
                        : "菜单粘贴：文本已交给官方通道。");
                return;
            }
        }
        private async Task OpenClipRoomOnCloud(string room)
        {
            string target;
            if (!ClipRoomSession.TryGetCloudLaunchUrl(room, out target) || !ready || closing || web == null || web.CoreWebView2 == null || !IsTrustedOrigin(web.CoreWebView2.Source))
            { SetStatus("尚未打开官方云机播放器；请先进入播放器再打开临时房间。不会读取或上传剪贴板。"); return; }
            string source = ClipboardPage(); int page = generation;
            if (source == null) { SetStatus("必须先连接云机播放器；不会跳转或购买服务。"); return; }
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront(); Activate(); web.Focus();
            await Task.Delay(120); // Let WinForms finish modal deactivation before checking the active player.
            if (closing || generation != page || !IsClipboardForeground() || source != ClipboardPage() || !web.ContainsFocus)
            { SetStatus("播放器窗口未恢复前台；未发送打开请求。"); return; }
            var state = await CallAdapter("status", new object[0]);
            object raw; var caps = state.TryGetValue("capabilities", out raw) ? raw as Dictionary<string, object> : null;
            if (!BoolOf(state, "ok") || caps == null || !BoolOf(caps, "openClipRoom")) { Tell("当前官方播放器没有确认安全的打开浏览器能力。请使用房间对话框中的完整网址，在云机浏览器手动打开。"); return; }
            if (closing || generation != page || !IsClipboardForeground() || source != ClipboardPage() || !web.ContainsFocus || !BoolOf(caps, "openClipRoom"))
            { SetStatus("云机窗口或连接状态已变化；未发送打开请求。"); return; }
            var result = await CallAdapter("openClipRoom", new object[] { target });
            if (generation == page && source == ClipboardPage())
                SetStatus(BoolOf(result, "ok") ? "已将临时房间网址交给当前云机浏览器；请在云机端确认并进入房间。" : "官方播放器未确认打开房间；请在云机浏览器手动输入该房间。");
        }
        private static Dictionary<string, object> Failure(string message) { return new Dictionary<string, object> { { "ok", false }, { "message", message } }; }
        private static bool BoolOf(Dictionary<string, object> obj, string key) { object value; return obj != null && obj.TryGetValue(key, out value) && value is bool && (bool)value; }
        private static string TextOf(Dictionary<string, object> obj, string key) { object value; return obj != null && obj.TryGetValue(key, out value) ? value as string : null; }
#if ORIENTATION_DIAGNOSTIC
        private static string DiagnosticValue(Dictionary<string, object> obj, string key)
        {
            object value; return obj != null && obj.TryGetValue(key, out value) ? Storage.Json.Serialize(value) : "null";
        }
#endif
        private void SetStatus(string text) { if (!closing && !IsDisposed) status.Text = text; }
        private void Tell(string text) { if (!closing && !IsDisposed) MessageBox.Show(this, text, "联通云手机", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        private void ShowHelp()
        {
            Tell("网页：" + Home + "\n本机数据：" + app.Store.Root + "\n当前账号配置：" + (account.StorageMode == "named" ? "共享目录中的独立命名 Profile" : "独立浏览器数据目录") + "\n\n最小化按钮或“更多 → 最小化到托盘”会隐藏当前窗口，不占任务栏。右下角通知区（可能在折叠区）图标双击恢复全部；右键可按账号恢复或退出全部。恢复时保留原来的正常/最大化状态。老板键只恢复它自己隐藏的窗口，不会唤醒已入托盘的窗口。\n关闭按钮仍真正关闭当前窗口；关闭最后一个窗口或托盘菜单“退出”会退出程序，保留 Cookies / 登录，不清理浏览器数据。\n保活与定时刷新相互独立，均默认关闭。定时刷新可能中断正在使用的云手机。\n\n“窗口尺寸”只改变电脑窗口大小；“云机分辨率”在播放器页通过官方设置选择设备/视频分辨率。\n\n快捷键：Ctrl+Shift+R 刷新、Ctrl+Shift+H 官方首页、Ctrl+Shift+T 置顶、Ctrl+Shift+L 平铺。\n网页中的普通输入、Ctrl+C / Ctrl+V 等浏览器操作照常保留。\n\n客户端不会记录 Token、短信验证码、页面消息或完整 URL。");
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Commands require Ctrl+Shift and never consume ordinary text, paste or phone keyboard shortcuts.
            if (keyData == (Keys.Control | Keys.Shift | Keys.R)) { ReloadPage(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.H)) { NavigateHome(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.T)) { pin.PerformClick(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.L)) { app.TileWindows(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        private void ScheduleSave() { if (!closing) { saveTimer.Stop(); saveTimer.Start(); } }
        private void SaveWindow()
        {
            if (!app.IsTiled)
            {
                Rectangle bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                account.Width = bounds.Width; account.Height = bounds.Height; account.X = bounds.X; account.Y = bounds.Y; account.HasPosition = true;
            }
            if (!app.SaveQuiet() && !savingWarning) { savingWarning = true; Tell("设置暂时无法保存。请检查本机可用空间及 LocalAppData 写入权限。浏览器登录数据不会被主动清理。"); }
        }
        private void OnWindowClosed(object sender, FormClosedEventArgs e)
        {
            closing = true; saveTimer.Stop(); refreshTimer.Stop(); routeProbeTimer.Stop();
            CancelPending();
            // WebView disposal flushes persistent profile storage. Never delete profiles/cookies or clear browsing data.
            web.Dispose(); saveTimer.Dispose(); refreshTimer.Dispose(); routeProbeTimer.Dispose();
        }
    }
}
