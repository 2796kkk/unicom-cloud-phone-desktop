using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace UnicomPhoneClient
{
    internal static class Program
    {
        internal static string IdentitySuffix { get { return WindowsIdentity.GetCurrent().User.Value.Replace('-', '_'); } }
        internal static string ResolveDataRoot(string[] args, string defaultRoot)
        {
            for (int i = 0; args != null && i + 1 < args.Length; i++)
                if (String.Equals(args[i], "--data-root", StringComparison.OrdinalIgnoreCase) && !String.IsNullOrWhiteSpace(args[i + 1]))
                    return Path.GetFullPath(args[i + 1]);
            return Path.GetFullPath(defaultRoot);
        }
        internal static bool IsOfflineUi(string[] args, string defaultRoot)
        {
            bool enabled = args != null && args.Any(a => String.Equals(a, "--offline-ui", StringComparison.OrdinalIgnoreCase));
            bool explicitRoot = false;
            for (int i = 0; args != null && i + 1 < args.Length; i++) if (String.Equals(args[i], "--data-root", StringComparison.OrdinalIgnoreCase)) { explicitRoot = true; break; }
            return enabled && explicitRoot && !UsesDefaultRoot(ResolveDataRoot(args, defaultRoot), defaultRoot);
        }
        private static string CanonicalDataRoot(string dataRoot)
        {
            return Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        internal static bool UsesDefaultRoot(string dataRoot, string defaultRoot)
        {
            return String.Equals(CanonicalDataRoot(dataRoot), CanonicalDataRoot(defaultRoot), StringComparison.OrdinalIgnoreCase);
        }
        internal static string InstanceName(string dataRoot, string defaultRoot, string identity, string suffix)
        {
            string prefix = "UnicomPhoneClient_" + identity;
            // The default profile is shared with V1, including by diagnostic builds.
            return UsesDefaultRoot(dataRoot, defaultRoot) ? prefix : prefix + "_" + InstanceKey(dataRoot) + suffix;
        }
        internal static string InstanceKey(string dataRoot)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(CanonicalDataRoot(dataRoot).ToUpperInvariant());
                byte[] hash = sha.ComputeHash(bytes);
                return BitConverter.ToString(hash, 0, 8).Replace("-", "");
            }
        }
#if ORIENTATION_DIAGNOSTIC
        internal const string InstanceSuffix = "_OrientationDiagnostic";
#else
        internal const string InstanceSuffix = "";
#endif
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "--self-test") return SelfTest.Run(args.Length > 1 ? args[1] : null);
            string dataRoot = ResolveDataRoot(args, Storage.DefaultRoot);
            bool requestedOfflineUi = args.Any(a => String.Equals(a, "--offline-ui", StringComparison.OrdinalIgnoreCase));
            bool offlineUi = IsOfflineUi(args, Storage.DefaultRoot);
            if (requestedOfflineUi && !offlineUi)
            {
                MessageBox.Show("离线界面模式必须使用显式指定的独立数据目录。", "安全检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }
            string pipeName = InstanceName(dataRoot, Storage.DefaultRoot, IdentitySuffix, InstanceSuffix);
            bool first;
            using (var mutex = new Mutex(true, "Local\\" + pipeName, out first))
            {
                if (!first)
                {
                    if (offlineUi) return 2;
                    try
                    {
                        using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out))
                        { pipe.Connect(4000); byte[] data = Encoding.ASCII.GetBytes("OPEN\n"); pipe.Write(data, 0, data.Length); pipe.Flush(); }
                    }
                    catch { MessageBox.Show("客户端已在运行，但暂时无法唤醒。请从任务栏打开现有窗口后重试。", "联通云手机", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                    return 0;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate { MessageBox.Show("操作未完成。请重试或关闭当前窗口后重新打开；登录数据会保留。", "联通云手机", MessageBoxButtons.OK, MessageBoxIcon.Warning); };
                try
                {
                    var storage = new Storage(dataRoot); bool recovered = storage.Load();
                    using (var context = new ClientContext(storage, pipeName, offlineUi))
                    {
                        context.Open(storage.Config.Accounts.First(a => a.Id == storage.Config.SelectedId));
                        if (offlineUi)
                        {
                            context.Open(new Account { Name = "合成测试 2" });
                            context.Open(new Account { Name = "合成测试 3" });
                            context.TileWindows();
                        }
                        if (recovered) MessageBox.Show("配置已从备份恢复，或已保留损坏副本。浏览器登录数据未清理。", "配置恢复", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Application.Run(context);
                    }
                    return 0;
                }
                catch { MessageBox.Show("客户端无法启动。请检查本机可用空间、LocalAppData 写入权限和 WebView2 Runtime。不会清理已有账号数据。", "联通云手机", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
    internal static class BossHotkey
    {
        internal const uint ModAlt = 0x0001, ModControl = 0x0002, ModShift = 0x0004, ModWin = 0x0008, ModNoRepeat = 0x4000;
        internal static bool IsValid(uint modifiers, uint key)
        {
            return (modifiers & 0x0007) != 0 && (modifiers & ~0x0007) == 0 && key >= 0x08 && key <= 0xFE && key != 0x10 && key != 0x11 && key != 0x12;
        }
        internal static string Format(uint modifiers, uint key)
        {
            var parts = new List<string>();
            if ((modifiers & ModControl) != 0) parts.Add("Ctrl"); if ((modifiers & ModAlt) != 0) parts.Add("Alt");
            if ((modifiers & ModShift) != 0) parts.Add("Shift"); if ((modifiers & ModWin) != 0) parts.Add("Win");
            try { parts.Add(((Keys)key).ToString()); } catch { parts.Add("VK-" + key); }
            return String.Join("+", parts.ToArray());
        }
    }
    internal static class WindowOrder
    {
        internal static string UpdateTopmost(List<string> order, string changedId, bool enabled, Func<string, bool> isEnabled)
        {
            order.Remove(changedId);
            if (enabled) order.Add(changedId);
            order.RemoveAll(id => !isEnabled(id));
            return order.Count == 0 ? null : order[order.Count - 1];
        }
    }
    internal sealed class ClientContext : ApplicationContext, IMessageFilter
    {
        private const int WmHotkey = 0x0312, BossHotkeyId = 0x534;
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        internal readonly Storage Store;
        private readonly Dictionary<string, MainWindow> windows = new Dictionary<string, MainWindow>();
        private readonly Dictionary<string, FormWindowState> hiddenStates = new Dictionary<string, FormWindowState>();
        private readonly Dictionary<string, Point> arrangedLastLocations = new Dictionary<string, Point>();
        private readonly List<string> topmostActivationOrder = new List<string>();
        private bool arrangingBounds;
        private bool changingVisibility;
        private bool exiting;
        private bool resourcesDisposed;
        private readonly Dictionary<string, FormWindowState> trayStates = new Dictionary<string, FormWindowState>();
        private readonly NotifyIcon trayIcon;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToolStripMenuItem trayAccounts;
        internal bool IsChangingWindowLayout { get { return arrangingBounds || changingVisibility || exiting; } }
        private Point arrangedOrigin;
        private bool hiddenByBossKey;
        private bool hotkeyRegistered;
        internal bool HotkeyRegistered { get { return hotkeyRegistered; } }
        private readonly Dictionary<string, WindowPlacement> tileSnapshots = new Dictionary<string, WindowPlacement>();
        private readonly Dictionary<string, WindowPlacement> deferredPlacements = new Dictionary<string, WindowPlacement>();
        private readonly Control dispatcher = new Control();
        private readonly bool offlineUi;
        internal bool IsTiled { get; private set; }
        internal int OpenWindowCount { get { return windows.Values.Count(w => !w.IsDisposed); } }
        private sealed class WindowPlacement
        {
            internal Rectangle Bounds;
            internal FormWindowState State;
            internal Size MinimumSize;
            internal bool TopMost;
        }
        private readonly Thread pipeThread;
        private readonly string pipeName;
        private volatile bool stopping;
        internal ClientContext(Storage store, string pipeName, bool offlineUi)
        {
            Store = store; this.pipeName = pipeName; this.offlineUi = offlineUi; dispatcher.CreateControl(); IntPtr force = dispatcher.Handle;
            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add(new ToolStripMenuItem("恢复全部窗口", null, delegate { RestoreAllFromTray(); }));
            trayAccounts = new ToolStripMenuItem("恢复账号窗口");
            trayMenu.Items.Add(trayAccounts);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(new ToolStripMenuItem("退出", null, delegate { CloseAll(); }));
            trayMenu.Opening += delegate { RebuildTrayAccounts(); };
            trayIcon = new NotifyIcon { Icon = SystemIcons.Application, Text = "联通云手机 · 双击恢复 / 右键选择账号", ContextMenuStrip = trayMenu, Visible = true };
            trayIcon.DoubleClick += delegate { RestoreAllFromTray(); };
            Application.AddMessageFilter(this);
            if (!offlineUi) RegisterConfiguredHotkey(true);
            if (!offlineUi) { pipeThread = new Thread(Listen); pipeThread.IsBackground = true; pipeThread.Start(); }
            else pipeThread = null;
        }
        private bool RegisterConfiguredHotkey(bool reportFailure)
        {
            IntPtr handle = dispatcher.Handle;
            if (hotkeyRegistered) { UnregisterHotKey(handle, BossHotkeyId); hotkeyRegistered = false; }
            uint modifiers = Store.Config.BossKeyModifiers | BossHotkey.ModNoRepeat;
            if (RegisterHotKey(handle, BossHotkeyId, modifiers, Store.Config.BossKeyVirtualKey))
            { hotkeyRegistered = true; return true; }
            if (reportFailure) MessageBox.Show("无法注册老板键 " + BossHotkey.Format(Store.Config.BossKeyModifiers, Store.Config.BossKeyVirtualKey) + "。该组合可能已被其他程序占用；原设置保持不变。", "快捷键冲突", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        internal bool TrySetBossHotkey(uint modifiers, uint key)
        {
            if (offlineUi || !BossHotkey.IsValid(modifiers, key)) return false;
            uint oldModifiers = Store.Config.BossKeyModifiers, oldKey = Store.Config.BossKeyVirtualKey;
            if (hotkeyRegistered) { UnregisterHotKey(dispatcher.Handle, BossHotkeyId); hotkeyRegistered = false; }
            if (!RegisterHotKey(dispatcher.Handle, BossHotkeyId, modifiers | BossHotkey.ModNoRepeat, key))
            {
                hotkeyRegistered = RegisterHotKey(dispatcher.Handle, BossHotkeyId, oldModifiers | BossHotkey.ModNoRepeat, oldKey);
                return false;
            }
            hotkeyRegistered = true;
            Store.Config.BossKeyModifiers = modifiers; Store.Config.BossKeyVirtualKey = key;
            if (!SaveQuiet())
            {
                UnregisterHotKey(dispatcher.Handle, BossHotkeyId); hotkeyRegistered = false;
                Store.Config.BossKeyModifiers = oldModifiers; Store.Config.BossKeyVirtualKey = oldKey;
                hotkeyRegistered = RegisterHotKey(dispatcher.Handle, BossHotkeyId, oldModifiers | BossHotkey.ModNoRepeat, oldKey);
                return false;
            }
            return true;
        }
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam.ToInt32() == BossHotkeyId) { ToggleBossHidden(); return true; }
            return false;
        }
        private bool IsManagedHidden(MainWindow window)
        {
            return trayStates.ContainsKey(window.AccountId) || hiddenStates.ContainsKey(window.AccountId);
        }
        private void RebuildTrayAccounts()
        {
            while (trayAccounts.DropDownItems.Count > 0) trayAccounts.DropDownItems[0].Dispose();
            foreach (MainWindow window in windows.Values.Where(w => !w.IsDisposed).OrderBy(w => w.Account.Name))
            {
                MainWindow target = window;
                var item = new ToolStripMenuItem(window.Account.Name + (IsManagedHidden(window) ? "（已隐藏）" : "（已显示）"), null, delegate { RestoreFromTray(target); });
                item.AccessibleDescription = "恢复此账号窗口，保留隐藏前的正常或最大化状态";
                trayAccounts.DropDownItems.Add(item);
            }
            trayAccounts.Enabled = trayAccounts.DropDownItems.Count > 0;
        }
        internal void MinimizeToTray(MainWindow window)
        {
            if (exiting || resourcesDisposed || window == null || window.IsDisposed || window.IsClosing || IsChangingWindowLayout) return;
            MainWindow registered;
            if (!windows.TryGetValue(window.AccountId, out registered) || registered != window) return;
            FormWindowState state;
            if (!trayStates.TryGetValue(window.AccountId, out state))
                state = window.WindowState == FormWindowState.Minimized ? window.LastNonMinimizedState : window.WindowState;
            trayStates[window.AccountId] = state;
            hiddenStates.Remove(window.AccountId); hiddenByBossKey = hiddenStates.Count > 0;
            changingVisibility = true;
            try { window.Hide(); window.ShowInTaskbar = false; }
            finally { changingVisibility = false; }
        }
        internal void RestoreFromTray(MainWindow window)
        {
            RestoreHiddenWindow(window);
            if (IsTiled) TileWindows();
            if (window != null && !window.IsDisposed && window.Visible) window.Activate();
        }
        private void RestoreHiddenWindow(MainWindow window)
        {
            if (exiting || resourcesDisposed || window == null || window.IsDisposed || window.IsClosing) return;
            FormWindowState state;
            if (!trayStates.TryGetValue(window.AccountId, out state) && !hiddenStates.TryGetValue(window.AccountId, out state))
                state = window.WindowState == FormWindowState.Minimized ? window.LastNonMinimizedState : window.WindowState;
            trayStates.Remove(window.AccountId); hiddenStates.Remove(window.AccountId);
            hiddenByBossKey = hiddenStates.Count > 0;
            changingVisibility = true;
            try
            {
                // Restore before Show: never expose a minimized taskbar button or re-enter tray hiding.
                window.ShowInTaskbar = true;
                WindowPlacement placement;
                if (deferredPlacements.TryGetValue(window.AccountId, out placement))
                {
                    window.WindowState = FormWindowState.Normal;
                    window.MinimumSize = placement.MinimumSize;
                    window.SetTopmostFromLayout(placement.TopMost);
                    window.Bounds = WindowLayout.Visible(placement.Bounds, Screen.FromRectangle(placement.Bounds).WorkingArea);
                    window.Account.Width = window.Width; window.Account.Height = window.Height;
                    window.Account.X = window.Left; window.Account.Y = window.Top; window.Account.HasPosition = true;
                    state = placement.State;
                    deferredPlacements.Remove(window.AccountId);
                }
                window.WindowState = placement == null && state != FormWindowState.Minimized ? state : FormWindowState.Normal;
                window.Show();
                if (placement != null)
                {
                    // Native minimized handles may replay their -32000 placement when shown.
                    // Establish real normal bounds after Show, then maximize, without pumping messages.
                    window.WindowState = FormWindowState.Normal;
                    window.Bounds = WindowLayout.Visible(placement.Bounds, Screen.FromRectangle(placement.Bounds).WorkingArea);
                }
                // Show/handle recreation can replay the native minimized placement; apply the target again.
                window.WindowState = state == FormWindowState.Minimized ? FormWindowState.Normal : state;
                if (IsTiled && arrangedLastLocations.ContainsKey(window.AccountId)) arrangedLastLocations[window.AccountId] = window.Location;
            }
            finally { changingVisibility = false; }
        }
        internal void RestoreAllFromTray()
        {
            var list = windows.Values.Where(w => !w.IsDisposed).ToList();
            foreach (MainWindow window in list) RestoreHiddenWindow(window);
            if (IsTiled) TileWindows();
            MainWindow activate = list.FirstOrDefault(w => w.Visible);
            if (activate != null) activate.Activate();
        }
        internal void CloseAll()
        {
            if (exiting) return;
            exiting = true;
            foreach (MainWindow window in windows.Values.Where(w => !w.IsDisposed).ToList()) window.Close();
            ExitThread();
        }
        private void ToggleBossHidden()
        {
            if (exiting || resourcesDisposed) return;
            var visible = windows.Values.Where(w => !w.IsDisposed && w.Visible).ToList();
            if (visible.Count > 0)
            {
                // An explicit OPEN can reveal one member; keep the other boss snapshots.
                foreach (MainWindow window in visible)
                {
                    hiddenStates[window.AccountId] = window.WindowState;
                    window.Hide();
                }
                hiddenByBossKey = hiddenStates.Count > 0;
            }
            else if (hiddenByBossKey)
            {
                MainWindow activate = null;
                foreach (var entry in hiddenStates.ToList())
                {
                    MainWindow window;
                    if (!windows.TryGetValue(entry.Key, out window) || window.IsDisposed) continue;
                    if (trayStates.ContainsKey(entry.Key)) continue;
                    RestoreHiddenWindow(window);
                    if (activate == null) activate = window;
                }
                hiddenStates.Clear(); hiddenByBossKey = false;
                if (IsTiled) TileWindows();
                if (activate != null) activate.Activate();
            }
        }
        private void Listen()
        {
            while (!stopping)
            {
                try
                {
                    var security = new PipeSecurity();
                    security.SetAccessRuleProtection(true, false);
                    security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
                    using (var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 256, security))
                    {
                        pipe.WaitForConnection();
                        byte[] data = new byte[5]; int read = 0;
                        while (read < data.Length)
                        {
                            IAsyncResult pending = pipe.BeginRead(data, read, data.Length - read, null, null);
                            if (!pending.AsyncWaitHandle.WaitOne(2000)) break;
                            int n = pipe.EndRead(pending); if (n == 0) break; read += n;
                        }
                        if (read == 5 && Encoding.ASCII.GetString(data) == "OPEN\n" && !stopping)
                            dispatcher.BeginInvoke((Action)delegate { if (!stopping) Open(Store.Config.Accounts.First(a => a.Id == Store.Config.SelectedId)); });
                    }
                }
                catch { if (stopping) return; Thread.Sleep(300); }
            }
        }
        internal void Open(Account account)
        {
            if (exiting || resourcesDisposed) return;
            MainWindow window;
            if (windows.TryGetValue(account.Id, out window))
            {
                // Explicit open (also the pipe OPEN handler) overrides this window's hiding reason only.
                RestoreFromTray(window); return;
            }
            if (!offlineUi) { Store.Config.SelectedId = account.Id; SaveQuiet(); }
            window = new MainWindow(this, account, offlineUi); windows.Add(account.Id, window);
            window.FormClosed += delegate
            {
                // SaveWindow has run. Persist independent bounds without showing or moving the closing form.
                WindowPlacement placement;
                if (deferredPlacements.TryGetValue(account.Id, out placement) || tileSnapshots.TryGetValue(account.Id, out placement))
                {
                    Rectangle bounds = placement.Bounds;
                    account.X = bounds.X; account.Y = bounds.Y; account.Width = bounds.Width; account.Height = bounds.Height;
                    account.HasPosition = true; SaveQuiet();
                }
                windows.Remove(account.Id);
                trayStates.Remove(account.Id); hiddenStates.Remove(account.Id);
                hiddenByBossKey = hiddenStates.Count > 0; topmostActivationOrder.Remove(account.Id);
                tileSnapshots.Remove(account.Id); deferredPlacements.Remove(account.Id); arrangedLastLocations.Remove(account.Id);
                if (!exiting)
                {
                    UpdateTileControls();
                    if (IsTiled && windows.Count > 0) TileWindows();
                }
                if (windows.Count == 0) { exiting = true; ExitThread(); }
            };
            UpdateTileControls();
            if (hiddenByBossKey && !windows.Values.Any(w => !w.IsDisposed && w.Visible))
            { hiddenStates[window.AccountId] = window.WindowState; return; }
            window.Show();
            if (window.Account.Topmost) { window.BringToFront(); window.Activate(); }
            if (IsTiled)
            {
                int left = windows.Values.Where(w => w != window && !IsManagedHidden(w) && w.WindowState != FormWindowState.Minimized && arrangedLastLocations.ContainsKey(w.AccountId))
                    .Select(w => WindowLayout.VisibleFrame(new Rectangle(arrangedLastLocations[w.AccountId], (w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds).Size), w.VisibleFrameInsets()).Right)
                    .DefaultIfEmpty(arrangedOrigin.X).Max();
                tileSnapshots[window.AccountId] = new WindowPlacement { Bounds = window.Bounds, State = FormWindowState.Normal, MinimumSize = window.MinimumSize, TopMost = window.Account.Topmost };
                window.SetTopmostFromLayout(window.Account.Topmost);
                arrangingBounds = true;
                try
                {
                    Padding insets = window.VisibleFrameInsets();
                    Size size = WindowLayout.VisibleFrame(window.Bounds, insets).Size;
                    window.Bounds = WindowLayout.OuterFrame(new Rectangle(new Point(left, arrangedOrigin.Y), size), insets);
                }
                finally { arrangingBounds = false; }
                if (window.Account.Topmost) { window.BringToFront(); window.Activate(); }
                arrangedLastLocations[window.AccountId] = window.Location;
                Store.Config.ArrangementWidth = Math.Max(Store.Config.ArrangementWidth, window.Right - arrangedOrigin.X);
                Store.Config.ArrangementHeight = Math.Max(Store.Config.ArrangementHeight, window.Bottom - arrangedOrigin.Y);
                Store.Config.ArrangementEnabled = true;
                SaveQuiet();
            }
            else if (Store.Config.ArrangementEnabled && windows.Count > 1) TileWindows();
        }
        internal void RefreshNames() { foreach (MainWindow window in windows.Values) window.RefreshAccounts(); }
        internal bool SaveQuiet()
        {
            try { Store.Save(); return true; }
            catch { return false; }
        }
        internal void TileWindows()
        {
            if (IsChangingWindowLayout || resourcesDisposed) return;
            var list = windows.Values.Where(w => !w.IsDisposed && !IsManagedHidden(w)).OrderBy(w =>
            {
                Point location;
                return IsTiled && arrangedLastLocations.TryGetValue(w.AccountId, out location)
                    ? location.X : (w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds).Left;
            }).ToList();
            if (list.Count == 0) return;
            Rectangle firstBounds = list[0].WindowState == FormWindowState.Normal ? list[0].Bounds : list[0].RestoreBounds;
            Rectangle work = Screen.FromRectangle(firstBounds).WorkingArea;
            if (!IsTiled)
            {
                tileSnapshots.Clear(); arrangedLastLocations.Clear();
                foreach (MainWindow window in list)
                    tileSnapshots[window.AccountId] = new WindowPlacement { Bounds = window.WindowState == FormWindowState.Normal ? window.Bounds : window.RestoreBounds, State = window.WindowState, MinimumSize = window.MinimumSize, TopMost = window.Account.Topmost };
                IsTiled = true;
                arrangedOrigin = new Point(work.Left, Math.Max(work.Top, list.Min(w => tileSnapshots[w.AccountId].Bounds.Top)));
                UpdateTileControls();
            }
            foreach (MainWindow window in list.Where(w => !tileSnapshots.ContainsKey(w.AccountId)))
                tileSnapshots[window.AccountId] = new WindowPlacement { Bounds = window.WindowState == FormWindowState.Normal ? window.Bounds : window.RestoreBounds, State = window.WindowState, MinimumSize = window.MinimumSize, TopMost = window.Account.Topmost };
            int left;
            arrangingBounds = true;
            try
            {
                foreach (MainWindow window in list)
                {
                    window.WindowState = FormWindowState.Normal;
                    window.SetTopmostFromLayout(window.Account.Topmost);
                    window.Show();
                }
                // Measure only restored windows; minimized and maximized bounds are not layout sizes.
                var insets = list.Select(w => w.VisibleFrameInsets()).ToList();
                var sizes = list.Select((w, i) => WindowLayout.VisibleFrame(w.Bounds, insets[i]).Size).ToList();
                var arranged = WindowLayout.ArrangeHorizontal(sizes, arrangedOrigin);
                for (int i = 0; i < list.Count; i++)
                {
                    MainWindow window = list[i];
                    window.Bounds = WindowLayout.OuterFrame(arranged[i], insets[i]);
                    arrangedLastLocations[window.AccountId] = window.Location;
                }
                left = arranged[arranged.Count - 1].Right;
            }
            finally { arrangingBounds = false; }
            Store.Config.ArrangementEnabled = true;
            Store.Config.ArrangementWidth = Math.Min(work.Width, Math.Max(1, left - arrangedOrigin.X));
            Store.Config.ArrangementHeight = list.Max(w => w.Height);
            SaveQuiet();
        }
        internal void OnTopmostPreferenceChanged(MainWindow source, bool value)
        {
            WindowPlacement placement;
            if (source != null && tileSnapshots.TryGetValue(source.AccountId, out placement)) placement.TopMost = value;
            if (source == null) return;
            string frontId = WindowOrder.UpdateTopmost(topmostActivationOrder, source.AccountId, value, delegate(string id) { MainWindow candidate; return windows.TryGetValue(id, out candidate) && !candidate.IsDisposed && candidate.Account.Topmost; });
            MainWindow front = value ? source : frontId != null && windows.ContainsKey(frontId) ? windows[frontId] : null;
            if (front != null && front.Visible) { front.BringToFront(); if (value) front.Activate(); }
        }
        internal void OnWindowActivated(MainWindow source)
        {
            if (source == null || !source.Account.Topmost) return;
            topmostActivationOrder.Remove(source.AccountId); topmostActivationOrder.Add(source.AccountId);
            source.BringToFront();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);
        private static void CheckTray(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private void CheckOfflineSavedBounds(Account account, Rectangle expected)
        {
            var saved = new Storage(Store.Root); saved.Load();
            var entry = saved.Config.Accounts.Single(x => x.Id == account.Id);
            CheckTray(entry.HasPosition && new Rectangle(entry.X, entry.Y, entry.Width, entry.Height) == expected,
                "Closing did not persist independent bounds for " + account.Name);
        }
        internal void VerifyOfflineTray(string scenario)
        {
            if (!offlineUi || windows.Count != 0) throw new InvalidOperationException();
            var accounts = new[] { new Account { Name = "托盘回归 A" }, new Account { Name = "托盘回归 B" }, new Account { Name = "托盘回归 C" } };
            try
            {
                foreach (Account account in accounts) Open(account);
                var a = windows[accounts[0].Id]; var b = windows[accounts[1].Id]; var c = windows[accounts[2].Id];
                CheckTray(!hotkeyRegistered && trayIcon.Visible && trayIcon.ContextMenuStrip == trayMenu, "Offline tray ownership/hotkey isolation");
                if (scenario == "native")
                {
                    // Exercise the actual native caption-minimize path, not a direct call to our hide helper.
                    SendMessage(a.Handle, 0x0112, new IntPtr(0xF020), IntPtr.Zero);
                    // Removing taskbar presence recreates the hidden handle; its live state can normalize.
                    // The contract is hidden/no taskbar plus preservation of the pre-minimize state.
                    CheckTray(!a.Visible && !a.ShowInTaskbar && trayStates.ContainsKey(a.AccountId) && trayStates[a.AccountId] == FormWindowState.Normal, "Native minimize did not hide/remove taskbar presence or preserve Normal snapshot");
                    CheckTray(b.Visible && b.ShowInTaskbar && c.Visible && c.ShowInTaskbar, "Minimize affected peers");
                    RebuildTrayAccounts();
                    CheckTray(trayAccounts.DropDownItems.Count == 3, "Dynamic account menu");
                    ((ToolStripMenuItem)trayAccounts.DropDownItems[0]).PerformClick();
                    CheckTray(a.Visible && a.ShowInTaskbar && a.WindowState == FormWindowState.Normal && !trayStates.ContainsKey(a.AccountId), "Per-account restore");
                    a.ExerciseOfflineTrayMenu();
                    CheckTray(!a.Visible && !a.ShowInTaskbar, "Discoverable tray action");
                    Open(accounts[0]);
                    CheckTray(a.Visible && a.ShowInTaskbar && trayStates.Count == 0, "Explicit OPEN must restore existing hidden form");
                }
                else if (scenario == "maximum")
                {
                    a.WindowState = FormWindowState.Maximized;
                    CheckTray(a.LastNonMinimizedState == FormWindowState.Maximized, "Maximized state tracking");
                    SendMessage(a.Handle, 0x0112, new IntPtr(0xF020), IntPtr.Zero);
                    CheckTray(!a.Visible && !a.ShowInTaskbar && trayStates[a.AccountId] == FormWindowState.Maximized, "Maximized native minimize snapshot");
                    RestoreAllFromTray();
                    CheckTray(a.Visible && a.ShowInTaskbar && a.WindowState == FormWindowState.Maximized, "Restore maximized window");
                    a.ExerciseOfflineTrayMenu(); RestoreFromTray(a);
                    CheckTray(a.Visible && a.WindowState == FormWindowState.Maximized, "Maximized menu restore");
                }
                else if (scenario == "boss")
                {
                    a.ExerciseOfflineTrayMenu(); ToggleBossHidden();
                    CheckTray(trayStates.Count == 1 && hiddenStates.Count == 2 && hiddenByBossKey, "Independent hiding reasons");
                    ToggleBossHidden();
                    CheckTray(!a.Visible && !a.ShowInTaskbar && b.Visible && c.Visible, "Boss restore woke tray window");
                    ToggleBossHidden(); Open(accounts[1]);
                    CheckTray(!a.Visible && !a.ShowInTaskbar && b.Visible && !c.Visible && hiddenStates.Count == 1 && hiddenStates.ContainsKey(c.AccountId), "Expected tray A, visible B, and boss-hidden C after explicit open");
                    b.WindowState = FormWindowState.Maximized;
                    ToggleBossHidden();
                    CheckTray(!a.Visible && !a.ShowInTaskbar && !b.Visible && !c.Visible && trayStates.Count == 1 && trayStates.ContainsKey(a.AccountId) && hiddenStates.Count == 2 && hiddenStates[b.AccountId] == FormWindowState.Maximized && hiddenStates.ContainsKey(c.AccountId), "Mixed toggle must hide B without losing C or taking ownership of A");
                    ToggleBossHidden();
                    CheckTray(!a.Visible && !a.ShowInTaskbar && b.Visible && b.ShowInTaskbar && b.WindowState == FormWindowState.Maximized && c.Visible && c.ShowInTaskbar && c.WindowState == FormWindowState.Normal && hiddenStates.Count == 0 && trayStates.ContainsKey(a.AccountId), "Boss restore must restore B and C to their saved states only");
                    ToggleBossHidden(); Open(accounts[1]);
                    b.ExerciseOfflineTrayMenu(); ToggleBossHidden();
                    CheckTray(!a.Visible && !b.Visible && c.Visible && hiddenStates.Count == 0 && !hiddenByBossKey, "Boss snapshot resurrected explicitly restored/tray-hidden window");
                    ToggleBossHidden(); RestoreAllFromTray();
                    CheckTray(windows.Values.All(w => w.Visible && w.ShowInTaskbar) && hiddenStates.Count == 0 && trayStates.Count == 0 && !hiddenByBossKey, "Restore all did not clear hiding reasons");
                    c.Close(); ToggleBossHidden(); Open(accounts[1]);
                    CheckTray(!windows.ContainsKey(accounts[2].Id) && !a.Visible && hiddenStates.ContainsKey(a.AccountId) && b.Visible, "New C requires mixed visibility and no existing C");
                    Open(accounts[2]); c = windows[accounts[2].Id];
                    CheckTray(c.Visible && c.ShowInTaskbar && !IsManagedHidden(c) && b.Visible && !a.Visible && hiddenStates.ContainsKey(a.AccountId), "Opening new C in mixed state must show C without revealing A");
                }
                else if (scenario == "layout")
                {
                    TileWindows(); a.WindowState = FormWindowState.Minimized;
                    CheckTray(!a.Visible && !a.ShowInTaskbar, "Arranged minimize recursed");
                    Rectangle hiddenBounds = a.RestoreBounds;
                    b.Location = new Point(b.Left + 17, b.Top + 13);
                    b.Size = new Size(b.Width + 21, b.Height + 9); OnArrangedWindowResized(b);
                    CheckTray(!a.Visible && !a.ShowInTaskbar && a.RestoreBounds == hiddenBounds, "Group geometry touched hidden minimized peer");
                    ToggleBossHidden(); TileWindows(); RestoreWindows();
                    CheckTray(windows.Values.All(w => !w.Visible) && !a.ShowInTaskbar, "Layout unhid boss/tray peers");
                    RestoreFromTray(b); TileWindows(); c.Close();
                    CheckTray(!a.Visible && !a.ShowInTaskbar && b.Visible && !windows.ContainsKey(c.AccountId), "Closing arranged peer unhid hidden window");
                    RestoreFromTray(a);
                    Rectangle af = WindowLayout.VisibleFrame(a.Bounds, a.VisibleFrameInsets());
                    Rectangle bf = WindowLayout.VisibleFrame(b.Bounds, b.VisibleFrameInsets());
                    CheckTray(a.Visible && a.ShowInTaskbar && af.Top == bf.Top && (af.Right == bf.Left || bf.Right == af.Left), "Restoring hidden arranged member after peer close overlapped visible peer");
                    a.ExerciseOfflineTrayMenu(); RestoreWindows();
                    CheckTray(!a.Visible && !a.ShowInTaskbar, "Restore layout unhid tray peer");
                }
                else if (scenario == "deferred-tray" || scenario == "deferred-boss")
                {
                    Rectangle work = Screen.PrimaryScreen.WorkingArea;
                    a.Bounds = new Rectangle(work.Left + 25, work.Top + 25, 350, 450);
                    b.Bounds = new Rectangle(work.Left + 55, work.Top + 55, 360, 460);
                    Rectangle originalA = a.Bounds, originalB = b.Bounds;
                    a.WindowState = FormWindowState.Maximized;
                    TileWindows();
                    if (scenario == "deferred-tray")
                    {
                        a.WindowState = FormWindowState.Minimized;
                        b.ExerciseOfflineTrayMenu();
                    }
                    else { ToggleBossHidden(); Open(accounts[2]); }
                    RestoreWindows();
                    CheckTray(!a.Visible && !b.Visible && deferredPlacements.Count == 2, "Ending arrangement lost hidden placement or unhid members");
                    if (scenario == "deferred-tray")
                    {
                        CheckTray(!a.ShowInTaskbar && !b.ShowInTaskbar, "Deferred layout exposed tray members");
                        RestoreFromTray(a);
                        CheckTray(!b.Visible && deferredPlacements.Count == 1, "Restoring one deferred member unhid peer");
                        RestoreFromTray(b);
                    }
                    else
                    {
                        CheckTray(c.Visible, "Explicitly opened C must remain visible after ending arrangement");
                        ToggleBossHidden();
                        CheckTray(!a.Visible && !b.Visible && !c.Visible && deferredPlacements.Count == 2, "Hiding C must not consume A or B's deferred placement");
                        ToggleBossHidden();
                        CheckTray(c.Visible && c.ShowInTaskbar, "Boss restore did not restore C");
                    }
                    CheckTray(a.Visible && a.ShowInTaskbar && a.WindowState == FormWindowState.Maximized && a.RestoreBounds == originalA, "Hidden maximized placement/state was not restored: state=" + a.WindowState + ", visible=" + a.Visible + ", taskbar=" + a.ShowInTaskbar + ", bounds=" + a.RestoreBounds + ", expected=" + originalA);
                    CheckTray(b.Visible && b.ShowInTaskbar && b.WindowState == FormWindowState.Normal && b.Bounds == originalB, "Hidden normal placement was not restored");
                    CheckTray(deferredPlacements.Count == 0 && trayStates.Count == 0 && hiddenStates.Count == 0, "Deferred placement was not consumed");
                    a.WindowState = FormWindowState.Normal;
                    CheckTray(a.Bounds == originalA, "Restored maximum lost original normal bounds");
                    if (scenario == "deferred-tray")
                    {
                        Store.Config.Accounts.Add(a.Account);
                        TileWindows(); CheckTray(a.Location != originalA.Location, "Exit test requires relocated A");
                        a.ExerciseOfflineTrayMenu();
                        bool woke = false; a.VisibleChanged += delegate { if (a.Visible) woke = true; };
                        RestoreWindows();
                        CheckTray(!IsTiled && !a.Visible && deferredPlacements.ContainsKey(a.AccountId), "Exit test requires a pending placement for hidden A");
                        CloseAll(); CheckOfflineSavedBounds(accounts[0], originalA);
                        CheckTray(a.IsDisposed && !woke, "Exit revealed deferred A");
                    }
                }
                else if (scenario == "close")
                {
                    a.ExerciseOfflineTrayMenu(); RebuildTrayAccounts(); a.Close(); RebuildTrayAccounts();
                    CheckTray(a.IsDisposed && !windows.ContainsKey(a.AccountId) && !trayStates.ContainsKey(a.AccountId) && trayAccounts.DropDownItems.Count == 2, "X/Close did not really close hidden window");
                    Store.Config.Accounts.Add(b.Account);
                    b.Top = c.Top + 35;
                    Rectangle original = b.Bounds;
                    TileWindows(); b.Width += 31; OnArrangedWindowResized(b);
                    Rectangle expected = new Rectangle(original.Location, b.Size);
                    CheckTray(expected.Width != original.Width && b.Location != original.Location, "Close test requires resized, relocated B");
                    b.Close(); CheckOfflineSavedBounds(accounts[1], expected);
                    c.Close();
                    CheckTray(resourcesDisposed && exiting && windows.Count == 0 && !trayIcon.Visible && trayMenu.IsDisposed, "Last-window cleanup");
                }
                else if (scenario == "exit")
                {
                    Store.Config.Accounts.Add(b.Account);
                    b.Top = a.Top + 35;
                    Rectangle original = b.Bounds;
                    TileWindows(); b.Width += 37; OnArrangedWindowResized(b);
                    Rectangle expected = new Rectangle(original.Location, b.Size);
                    CheckTray(b.Location != original.Location && expected.Width != original.Width, "Exit test requires resized, relocated B");
                    a.ExerciseOfflineTrayMenu(); ToggleBossHidden();
                    ((ToolStripMenuItem)trayMenu.Items[3]).PerformClick();
                    CheckOfflineSavedBounds(accounts[1], expected);
                    CheckTray(a.IsDisposed && b.IsDisposed && c.IsDisposed && windows.Count == 0 && trayStates.Count == 0 && hiddenStates.Count == 0 && resourcesDisposed && trayMenu.IsDisposed && !trayIcon.Visible, "Snapshot Close-all cleanup");
                    CloseAll();
                }
                else throw new InvalidOperationException("Unknown tray regression");
            }
            finally { CloseAll(); }
        }
        internal void VerifyOfflineRestoredArrangement()
        {
            if (!offlineUi || windows.Count != 0) throw new InvalidOperationException();
            var members = new List<MainWindow>();
            try
            {
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                for (int i = 0; i < 3; i++)
                {
                    var account = new Account { Name = "排列状态回归 " + i };
                    var window = new MainWindow(this, account, true);
                    members.Add(window);
                    window.Bounds = new Rectangle(work.Left + 40 + i * 40, work.Top + 40, 340 + i * 20, 460 + i * 20);
                    windows.Add(account.Id, window);
                }
                var normalSizes = members.Select(w => w.Size).ToList();
                members[1].WindowState = FormWindowState.Minimized;
                members[2].WindowState = FormWindowState.Maximized;
                if (members[1].WindowState != FormWindowState.Minimized || members[2].WindowState != FormWindowState.Maximized)
                    throw new InvalidOperationException("Offline window states could not be established.");

                TileWindows();
                var frames = members.Select(w => WindowLayout.VisibleFrame(w.Bounds, w.VisibleFrameInsets())).ToList();
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].WindowState != FormWindowState.Normal || members[i].Size != normalSizes[i]
                        || frames[i].Top != frames[0].Top || (i > 0 && frames[i - 1].Right != frames[i].Left))
                        throw new InvalidOperationException("Arrangement did not retain normal window sizes and visible adjacency.");
                }
                RestoreWindows();
                if (members[0].WindowState != FormWindowState.Normal || members[1].WindowState != FormWindowState.Minimized
                    || members[2].WindowState != FormWindowState.Maximized)
                    throw new InvalidOperationException("Exiting arrangement did not restore the original window states.");
            }
            finally
            {
                IsTiled = false;
                tileSnapshots.Clear(); arrangedLastLocations.Clear(); windows.Clear();
                foreach (MainWindow window in members) window.Dispose();
            }
        }
        internal void VerifyOfflineMoveWiring()
        {
            if (!offlineUi || windows.Count != 0) throw new InvalidOperationException();
            var members = new List<MainWindow>();
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    var account = new Account { Name = "窗口移动回归 " + i };
                    var window = new MainWindow(this, account, true);
                    members.Add(window);
                    window.Bounds = new Rectangle(40 + i * 410, 70, 410, 500 + i * 20);
                    windows.Add(account.Id, window);
                    arrangedLastLocations.Add(account.Id, window.Location);
                }
                arrangedOrigin = members[0].Location;
                IsTiled = true;
                var before = members.Select(w => w.Bounds).ToList();
                // Set only the middle Form's location: its real WinForms Move event must move both neighbors.
                members[1].Location = new Point(before[1].X + 45, before[1].Y + 28);
                for (int i = 0; i < members.Count; i++)
                {
                    Rectangle expected = before[i]; expected.Offset(45, 28);
                    if (members[i].Bounds != expected || members[i].Visible)
                        throw new InvalidOperationException("Offline Form.Move did not propagate the expected bounds.");
                }

                Rectangle left = members[0].Bounds, middle = members[1].Bounds, right = members[2].Bounds;
                var proposed = new Rectangle(middle.X - 25, middle.Y - 18, middle.Width + 25, middle.Height + 18);
                members[1].ExerciseOfflineBorderSizing(proposed, delegate
                {
                    if (members[0].Bounds != left || members[2].Bounds != right)
                        throw new InvalidOperationException("A border resize was treated as a group move.");
                });
                if (members[0].Bounds != left || members[1].Bounds != new Rectangle(middle.Location, proposed.Size)
                    || members[2].Bounds != new Rectangle(new Point(middle.X + proposed.Width, middle.Y), right.Size))
                    throw new InvalidOperationException("Border resize reflow did not preserve the row alignment.");
            }
            finally
            {
                IsTiled = false;
                arrangedLastLocations.Clear(); windows.Clear();
                foreach (MainWindow window in members) window.Dispose();
            }
        }
        internal void OnArrangedWindowMoved(MainWindow source)
        {
            if (!IsTiled || IsChangingWindowLayout || source == null || source.IsClosing || IsManagedHidden(source) || source.WindowState != FormWindowState.Normal) return;
            Point previous;
            if (!arrangedLastLocations.TryGetValue(source.AccountId, out previous)) { arrangedLastLocations[source.AccountId] = source.Location; return; }
            int dx = source.Left - previous.X, dy = source.Top - previous.Y;
            if (dx == 0 && dy == 0) return;
            List<MainWindow> group = windows.Values.Where(w => !w.IsDisposed && !IsManagedHidden(w) && w.WindowState != FormWindowState.Minimized && arrangedLastLocations.ContainsKey(w.AccountId)).OrderBy(w => arrangedLastLocations[w.AccountId].X).ToList();
            var originalBounds = group.Select(w => WindowLayout.VisibleFrame(new Rectangle(arrangedLastLocations[w.AccountId], (w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds).Size), w.VisibleFrameInsets())).ToList();
            var movedBounds = WindowLayout.TranslateWindows(originalBounds, dx, dy);
            arrangingBounds = true;
            try
            {
                for (int i = 0; i < group.Count; i++)
                {
                    group[i].Bounds = WindowLayout.OuterFrame(movedBounds[i], group[i].VisibleFrameInsets());
                    arrangedLastLocations[group[i].AccountId] = group[i].Location;
                }
            }
            finally { arrangingBounds = false; }
            arrangedOrigin = new Point(arrangedOrigin.X + dx, arrangedOrigin.Y + dy);
            arrangedLastLocations[source.AccountId] = source.Location;
        }
        internal void OnArrangedWindowResized(MainWindow source)
        {
            if (!IsTiled || IsChangingWindowLayout || source == null || source.IsClosing || IsManagedHidden(source) || source.WindowState != FormWindowState.Normal) return;
            WindowPlacement previousPlacement;
            if (tileSnapshots.TryGetValue(source.AccountId, out previousPlacement))
            {
                Rectangle b = previousPlacement.Bounds;
                previousPlacement.Bounds = new Rectangle(b.X, b.Y, source.Width, source.Height);
            }
            List<MainWindow> list = windows.Values.Where(w => !w.IsDisposed && !IsManagedHidden(w) && w.WindowState != FormWindowState.Minimized && arrangedLastLocations.ContainsKey(w.AccountId)).OrderBy(w => arrangedLastLocations[w.AccountId].X).ToList();
            int index = list.FindIndex(w => w.AccountId == source.AccountId);
            if (index < 0) return;
            WindowPlacement sourcePlacement;
            if (tileSnapshots.TryGetValue(source.AccountId, out sourcePlacement)) sourcePlacement.TopMost = source.Account.Topmost;
            var currentBounds = list.Select(w => WindowLayout.VisibleFrame(new Rectangle(arrangedLastLocations[w.AccountId], (w.WindowState == FormWindowState.Normal ? w.Bounds : w.RestoreBounds).Size), w.VisibleFrameInsets())).ToList();
            Padding sourceInsets = source.VisibleFrameInsets();
            Rectangle requestedFrame = WindowLayout.VisibleFrame(source.Bounds, sourceInsets);
            var reflowed = WindowLayout.ReflowAfterResize(currentBounds, index, requestedFrame);
            arrangingBounds = true;
            try
            {
                source.Bounds = WindowLayout.OuterFrame(reflowed[index], sourceInsets);
                if (index == 0) arrangedOrigin = reflowed[0].Location;
                arrangedLastLocations[source.AccountId] = source.Location;
                for (int i = index + 1; i < list.Count; i++)
                {
                    list[i].Bounds = WindowLayout.OuterFrame(reflowed[i], list[i].VisibleFrameInsets());
                    arrangedLastLocations[list[i].AccountId] = list[i].Location;
                }
            }
            finally { arrangingBounds = false; }
            WindowPlacement resizedPlacement;
            if (tileSnapshots.TryGetValue(source.AccountId, out resizedPlacement)) resizedPlacement.Bounds = WindowLayout.ResizePreservingPosition(resizedPlacement.Bounds, source.Size);
            int left = reflowed.Count == 0 ? arrangedOrigin.X : reflowed[reflowed.Count - 1].Right;
            Store.Config.ArrangementWidth = Math.Max(1, Math.Min(20000, left - arrangedOrigin.X));
            Store.Config.ArrangementHeight = Math.Max(1, list.Max(w => w.Bottom) - arrangedOrigin.Y);
            SaveQuiet();
        }
        internal void RestoreWindows()
        {
            if (!IsTiled || IsChangingWindowLayout || resourcesDisposed) return;
            arrangingBounds = true;
            try
            {
            foreach (MainWindow window in windows.Values.Where(w => !w.IsDisposed).ToList())
            {
                WindowPlacement placement;
                if (IsManagedHidden(window))
                {
                    if (tileSnapshots.TryGetValue(window.AccountId, out placement)) deferredPlacements[window.AccountId] = placement;
                    continue;
                }
                window.WindowState = FormWindowState.Normal;
                if (!tileSnapshots.TryGetValue(window.AccountId, out placement))
                {
                    Rectangle initial = window.Account.HasPosition
                        ? new Rectangle(window.Account.X, window.Account.Y, window.Account.Width, window.Account.Height)
                        : WindowLayout.InitialWindowBounds(Screen.FromControl(window).WorkingArea, window.Size, windows.Values.Where(w => !w.IsDisposed).ToList().IndexOf(window));
                    placement = new WindowPlacement { Bounds = initial, State = FormWindowState.Normal, MinimumSize = window.MinimumSize, TopMost = window.Account.Topmost };
                }
                window.MinimumSize = placement.MinimumSize;
                window.SetTopmostFromLayout(placement.TopMost);
                window.Bounds = WindowLayout.Visible(placement.Bounds, Screen.FromRectangle(placement.Bounds).WorkingArea);
                window.Account.Width = window.Width; window.Account.Height = window.Height; window.Account.X = window.Left; window.Account.Y = window.Top; window.Account.HasPosition = true;
                if (placement.State != FormWindowState.Normal) window.WindowState = placement.State;
            }
            }
            finally { arrangingBounds = false; }
            IsTiled = false; tileSnapshots.Clear(); arrangedLastLocations.Clear();
            Store.Config.ArrangementEnabled = false; SaveQuiet(); UpdateTileControls();
        }
        internal void UpdateTileControls()
        {
            foreach (MainWindow window in windows.Values.Where(w => !w.IsDisposed)) window.UpdateTileControl(IsTiled);
        }
        private void DisposeResources()
        {
            if (resourcesDisposed) return;
            resourcesDisposed = true; stopping = true;
            Application.RemoveMessageFilter(this);
            if (hotkeyRegistered) { UnregisterHotKey(dispatcher.Handle, BossHotkeyId); hotkeyRegistered = false; }
            trayIcon.Visible = false; trayIcon.Dispose(); trayMenu.Dispose();
            dispatcher.Dispose();
        }
        protected override void ExitThreadCore()
        {
            DisposeResources();
            base.ExitThreadCore();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (!exiting) CloseAll();
                DisposeResources();
            }
            base.Dispose(disposing);
        }
        internal void ConfigureBossHotkey(IWin32Window owner)
        {
            if (offlineUi) { MessageBox.Show(owner, "离线布局验收模式不注册系统级快捷键。", "功能禁用", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            uint oldModifiers = Store.Config.BossKeyModifiers, oldKey = Store.Config.BossKeyVirtualKey;
            if (hotkeyRegistered) { UnregisterHotKey(dispatcher.Handle, BossHotkeyId); hotkeyRegistered = false; }
            using (var dialog = new BossHotkeyDialog(oldModifiers, oldKey))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK)
                {
                    hotkeyRegistered = RegisterHotKey(dispatcher.Handle, BossHotkeyId, oldModifiers | BossHotkey.ModNoRepeat, oldKey);
                    return;
                }
                if (!TrySetBossHotkey(dialog.Modifiers, dialog.VirtualKey))
                    MessageBox.Show(owner, hotkeyRegistered ? "无法应用该快捷键，可能已被占用，或设置无法保存。原快捷键仍有效。" : "新旧快捷键都未能注册；设置文件未改动，但老板键当前不可用。请关闭冲突程序后重新打开设置页。", "快捷键未更改", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else MessageBox.Show(owner, "老板键已设置为 " + BossHotkey.Format(dialog.Modifiers, dialog.VirtualKey) + "。再按一次可恢复隐藏前可见的窗口。隐藏不会自动开启保活。", "设置完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
    internal static class SelfTest
    {
        internal static int Run(string output)
        {
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string runUtc = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            var results = new List<object>(); bool passed = true;
            Action<string, Action> test = delegate(string name, Action action)
            {
                try { action(); results.Add(new { name = name, passed = true }); }
                catch (Exception error) { passed = false; results.Add(new { name = name, passed = false, error = error.GetType().Name + " (0x" + error.HResult.ToString("X8") + ")" }); }
            };
            Storage storage = new Storage(root); Account first = null, second = null;
            test("offline_ui_requires_explicit_nondefault_root_and_skips_webview", delegate {
                string rootA = Path.Combine(root, "offline-ui");
                Require(!Program.IsOfflineUi(new[] { "--offline-ui" }, root));
                Require(!Program.IsOfflineUi(new[] { "--offline-ui", "--data-root", root }, root));
                Require(Program.IsOfflineUi(new[] { "--offline-ui", "--data-root", rootA }, root));
                Require(!MainWindow.ShouldInitializeBrowser(true));
                Require(MainWindow.ShouldInitializeBrowser(false));
            });
            test("data_root_isolation_and_canonical_instance_identity", delegate {
                string rootA = Path.Combine(root, "candidate-a"), rootB = Path.Combine(root, "candidate-b");
                Require(Program.ResolveDataRoot(new[] { "--data-root", rootA }, root) == Path.GetFullPath(rootA));
                Require(Program.ResolveDataRoot(new[] { "--data-root", rootA }, root) == Program.ResolveDataRoot(new[] { "--data-root", Path.Combine(rootA, ".") }, root));
                Require(Program.InstanceKey(rootA) == Program.InstanceKey(Path.Combine(rootA, ".")));
                Require(Program.InstanceKey(rootA) != Program.InstanceKey(rootB));
                Require(Program.ResolveDataRoot(new string[0], root) == Path.GetFullPath(root));
                Require(Program.InstanceName(root, root, "user", "_Diagnostic") == "UnicomPhoneClient_user");
                Require(Program.InstanceName(rootA, root, "user", "_Diagnostic") == "UnicomPhoneClient_user_" + Program.InstanceKey(rootA) + "_Diagnostic");
            });
            test("offline_arrangement_uses_restored_sizes_and_restores_original_states", delegate {
                var layoutStorage = new Storage(Path.Combine(root, "restore-wiring"));
                layoutStorage.Load();
                using (var context = new ClientContext(layoutStorage, "", true)) context.VerifyOfflineRestoredArrangement();
                Require(!Directory.Exists(Path.Combine(layoutStorage.Root, "BrowserData")));
            });
            test("offline_form_move_event_updates_both_neighbors", delegate {
                var layoutStorage = new Storage(Path.Combine(root, "move-wiring"));
                layoutStorage.Load();
                using (var context = new ClientContext(layoutStorage, "", true)) context.VerifyOfflineMoveWiring();
                Require(!Directory.Exists(Path.Combine(layoutStorage.Root, "BrowserData")));
            });
            string[] trayScenarios = { "native", "maximum", "boss", "layout", "close", "exit", "deferred-tray", "deferred-boss" };
            string[] trayTestNames = {
                "offline_tray_native_minimize_taskbar_per_account_and_open_restore",
                "offline_tray_native_maximized_state_restoration",
                "offline_tray_boss_snapshot_separation_and_explicit_restore",
                "offline_tray_hidden_geometry_layout_and_peer_close_stay_hidden",
                "offline_tray_real_close_last_window_cleanup",
                "offline_tray_exit_closes_snapshot_and_disposes_icon_menu",
                "offline_tray_hidden_layout_exit_restores_original_normal_and_maximized_placements",
                "offline_boss_hidden_layout_exit_restores_original_normal_and_maximized_placements"
            };
            for (int i = 0; i < trayScenarios.Length; i++)
            {
                string scenario = trayScenarios[i];
                test(trayTestNames[i], delegate {
                    var trayStorage = new Storage(Path.Combine(root, "tray-" + scenario)); trayStorage.Load();
                    using (var context = new ClientContext(trayStorage, "", true)) context.VerifyOfflineTray(scenario);
                    Require(!Directory.Exists(Path.Combine(trayStorage.Root, "BrowserData")));
                });
            }
            test("defaults_no_network_no_keepalive_no_refresh", delegate {
                storage.Load(); first = storage.Config.Accounts[0]; second = new Account { Name = "隔离测试" }; storage.Config.Accounts.Add(second);
                Require(!first.Keepalive && !first.AutoRefresh && !first.Landscape && first.RemoteResolution == -1);
                Require(!second.Keepalive && !second.AutoRefresh && !second.Landscape);
                Require(storage.Config.BossKeyModifiers == (BossHotkey.ModControl | BossHotkey.ModAlt) && storage.Config.BossKeyVirtualKey == (uint)Keys.H);
                Require(BossHotkey.IsValid(storage.Config.BossKeyModifiers, storage.Config.BossKeyVirtualKey));
                Require(!BossHotkey.IsValid(0, (uint)Keys.H) && !BossHotkey.IsValid(BossHotkey.ModControl | 0x20, (uint)Keys.H));
                Require(BossHotkey.Format(storage.Config.BossKeyModifiers, storage.Config.BossKeyVirtualKey) == "Ctrl+Alt+H");
            });
            test("topmost_activation_order_drops_disabled_windows", delegate {
                var order = new List<string>();
                Func<string, bool> enabled = delegate(string id) { return id == "A" || id == "B"; };
                Require(WindowOrder.UpdateTopmost(order, "A", true, enabled) == "A");
                Require(WindowOrder.UpdateTopmost(order, "B", true, enabled) == "B");
                enabled = delegate(string id) { return id == "A"; };
                Require(WindowOrder.UpdateTopmost(order, "B", false, enabled) == "A");
                Require(order.Count == 1 && order[0] == "A");
                enabled = delegate(string id) { return false; };
                Require(WindowOrder.UpdateTopmost(order, "A", false, enabled) == null && order.Count == 0);
            });
            test("named_profiles_shared_udf_distinct_names", delegate {
                Require(storage.DataFolder(first) == storage.DataFolder(second)); Require(storage.ProfileName(first) != storage.ProfileName(second));
                string before = storage.ProfileName(first); first.Name = "重命名后"; Require(before == storage.ProfileName(first));
            });
            test("fallback_folders_are_isolated", delegate {
                first.StorageMode = "isolated"; second.StorageMode = "isolated";
                Require(storage.DataFolder(first) != storage.DataFolder(second)); first.StorageMode = "named"; second.StorageMode = "named";
            });
            test("config_roundtrip_independent_timers", delegate {
                first.Keepalive = true; first.AutoRefresh = false; second.AutoRefresh = true; second.Keepalive = false; storage.Save();
                var round = new Storage(root); round.Load(); Require(round.Config.Accounts[0].Keepalive && !round.Config.Accounts[0].AutoRefresh);
                Require(!round.Config.Accounts[1].Keepalive && round.Config.Accounts[1].AutoRefresh);
                first.Landscape = true; first.RemoteResolution = 1280; second.Landscape = false; second.RemoteResolution = 1920; storage.Save();
                round = new Storage(root); round.Load();
                Require(round.Config.Accounts[0].Landscape && round.Config.Accounts[0].RemoteResolution == 1280);
                Require(!round.Config.Accounts[1].Landscape && round.Config.Accounts[1].RemoteResolution == 1920);
                first.Keepalive = false; second.AutoRefresh = false;
                storage.Config.BossKeyModifiers = BossHotkey.ModControl | BossHotkey.ModShift;
                storage.Config.BossKeyVirtualKey = (uint)Keys.J;
                storage.Config.ArrangementEnabled = true; storage.Config.ArrangementWidth = 1234; storage.Config.ArrangementHeight = 876;
                storage.Save();
                round = new Storage(root); round.Load();
                Require(round.Config.ArrangementEnabled && round.Config.ArrangementWidth == 1234 && round.Config.ArrangementHeight == 876);
                Require(round.Config.BossKeyModifiers == (BossHotkey.ModControl | BossHotkey.ModShift) && round.Config.BossKeyVirtualKey == (uint)Keys.J);
                round.Config.BossKeyModifiers = 0; round.Config.BossKeyVirtualKey = 0; round.Save();
                round = new Storage(root); round.Load();
                Require(round.Config.BossKeyModifiers == (BossHotkey.ModControl | BossHotkey.ModAlt) && round.Config.BossKeyVirtualKey == (uint)Keys.H);
                storage.Config.BossKeyModifiers = BossHotkey.ModControl | BossHotkey.ModAlt; storage.Config.BossKeyVirtualKey = (uint)Keys.H; storage.Save();
                var legacyConfig = Storage.Json.DeserializeObject(File.ReadAllText(storage.ConfigFile)) as Dictionary<string, object>;
                Require(legacyConfig != null && legacyConfig.Remove("BossKeyModifiers") && legacyConfig.Remove("BossKeyVirtualKey"));
                File.WriteAllText(storage.ConfigFile, Storage.Json.Serialize(legacyConfig), Encoding.UTF8);
                round = new Storage(root); round.Load();
                Require(round.Config.BossKeyModifiers == (BossHotkey.ModControl | BossHotkey.ModAlt) && round.Config.BossKeyVirtualKey == (uint)Keys.H);
            });
            test("dpapi_roundtrip_ciphertext_and_account_binding", delegate {
                string token = "offline-test-" + Guid.NewGuid().ToString("N"); storage.SaveToken(first, token); Require(storage.LoadToken(first) == token);
                Require(!Encoding.UTF8.GetString(File.ReadAllBytes(storage.VaultPath(first))).Contains(token));
                File.Copy(storage.VaultPath(first), storage.VaultPath(second)); bool rejected = false;
                try { storage.LoadToken(second); } catch (System.Security.Cryptography.CryptographicException) { rejected = true; } Require(rejected);
                Require(!File.ReadAllText(storage.ConfigFile).Contains(token));
            });
            test("dpapi_vault_262145_bytes_rejected_before_unprotect_valid_roundtrip_retained", delegate {
                var vaultStorage = new Storage(Path.Combine(root, "oversized-vault")); vaultStorage.Load();
                Account account = vaultStorage.Config.Accounts[0];
                string token = "offline-vault-bound-" + Guid.NewGuid().ToString("N");
                vaultStorage.SaveToken(account, token);
                Require(vaultStorage.LoadToken(account) == token);
                string path = vaultStorage.VaultPath(account);
                byte[] validCiphertext = File.ReadAllBytes(path);
                try
                {
                    // Invalid DPAPI data must hit the file-size guard, not Unprotect's CryptographicException.
                    File.WriteAllBytes(path, new byte[262145]);
                    Require(new FileInfo(path).Length == 262145);
                    bool rejectedBeforeUnprotect = false;
                    try { vaultStorage.LoadToken(account); }
                    catch (InvalidDataException) { rejectedBeforeUnprotect = true; }
                    Require(rejectedBeforeUnprotect);
                }
                finally { File.WriteAllBytes(path, validCiphertext); }
                Require(vaultStorage.LoadToken(account) == token);
            });
            test("token_input_accepts_jwt_bearer_and_token_json", delegate {
                string header = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\"}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"sub\":\"synthetic-user\"}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                string jwt = header + "." + payload + ".synthetic-signature_123";
                string normalized; string message;
                Require(TokenInput.TryNormalize(jwt, out normalized, out message) && normalized == jwt);
                Require(TokenInput.TryNormalize("Bearer " + jwt, out normalized, out message) && normalized == jwt);
                Require(TokenInput.TryNormalize("{\"token\":\"" + jwt + "\"}", out normalized, out message) && normalized == jwt);
                Require(TokenInput.TryNormalize("Bearer " + jwt.Replace(".", ".\r\n"), out normalized, out message) && normalized == jwt);
                Require(TokenInput.TryNormalize("{\"data\":{\"access_token\":\"" + jwt + "\"}}", out normalized, out message) && normalized == jwt);
                Require(TokenInput.TryNormalize("{\"credentials\":{\"accessToken\":\"" + jwt + "\"}}", out normalized, out message) && normalized == jwt);
            });
            test("token_input_rejects_incomplete_or_ambiguous_text", delegate {
                string normalized; string message;
                Require(!TokenInput.TryNormalize("not-a-token", out normalized, out message) && !String.IsNullOrEmpty(message));
                Require(!TokenInput.TryNormalize("a.b.c", out normalized, out message));
                Require(!TokenInput.TryNormalize("{\"access_token\":\"a.b.c\"}", out normalized, out message));
                Require(!TokenInput.TryNormalize("{bad json", out normalized, out message));
                Require(!TokenInput.TryNormalize("a.b.c\n", out normalized, out message));
            });
            test("home_is_generic_official_root", delegate {
                Require(MainWindow.Home == "https://uphone.wo-adv.cn/");
                Require(MainWindow.Home.IndexOf("1143867", StringComparison.Ordinal) < 0);
            });
            test("origin_scheme_port_and_subdomain_restrictions", delegate {
                Require(MainWindow.IsTrustedOrigin("https://uphone.wo-adv.cn/cloudphone/"));
                Require(!MainWindow.IsTrustedOrigin("http://uphone.wo-adv.cn/")); Require(!MainWindow.IsTrustedOrigin("https://uphone.wo-adv.cn.evil.test/"));
                Require(!MainWindow.IsTrustedOrigin("https://uphone.wo-adv.cn:444/")); Require(!MainWindow.IsTrustedOrigin("about:blank"));
                Require(!MainWindow.IsTrustedOrigin("https://example.org/"));
            });
            test("timed_refresh_requires_same_trusted_home_route_and_generation", delegate {
                var home = new Uri("https://uphone.wo-adv.cn/#/home");
                Require(MainWindow.MayRefreshPage(home, home, 4, 4));
                Require(!MainWindow.MayRefreshPage(home, new Uri("https://uphone.wo-adv.cn/#/phone?id=1"), 4, 4));
                Require(!MainWindow.MayRefreshPage(home, new Uri("https://uphone.wo-adv.cn/#/home?tab=2"), 4, 4));
                Require(!MainWindow.MayRefreshPage(home, home, 4, 5));
                Require(!MainWindow.MayRefreshPage(home, new Uri("https://evil.example/#/home"), 4, 4));
                Require(!MainWindow.MayRefreshPage(null, home, 4, 4));
            });
            test("portrait_size_and_visible_bounds", delegate {
                var work = new Rectangle(0, 0, 1920, 1080); Size p = WindowLayout.Preset(390, 760, 90, work); Require(p.Width == 390 && p.Height == 850);
                Size exactViewport = WindowLayout.Preset(390, 760, 0, work); Require(exactViewport.Width == 390 && exactViewport.Height == 760);
                Size outer = WindowLayout.Preset(390, 760, 118, work); Require(outer.Width == 390 && outer.Height == 878);
                Rectangle r = WindowLayout.Visible(new Rectangle(-5000, 9000, 7000, 7000), work); Require(work.Contains(r));
            });
            test("orientation_window_size_does_not_retain_portrait_height_in_landscape", delegate {
                Size calculated = new Size(700, 394);
                Size horizontal = WindowLayout.OrientationWindowViewport(calculated, new Size(432, 857), true);
                Size vertical = WindowLayout.OrientationWindowViewport(new Size(405, 720), new Size(432, 857), false);
                Require(horizontal == calculated);
                Require(vertical == new Size(405, 857));
            });
            test("orientation_viewport_matches_phone_aspect_ratio", delegate {
                Size portrait = WindowLayout.OrientationViewport(new Size(432, 857), false, 1920);
                Size landscape = WindowLayout.OrientationViewport(new Size(432, 857), true, 1920);
                Require(portrait.Width < portrait.Height && Math.Abs(portrait.Width / (double)portrait.Height - 1080.0 / 1920.0) < 0.002);
                Require(landscape.Width > landscape.Height && Math.Abs(landscape.Width / (double)landscape.Height - 1920.0 / 1080.0) < 0.002);
                Require(landscape.Height == portrait.Width);
                Size portrait720 = WindowLayout.OrientationViewport(new Size(432, 857), new Size(410, 780), false, 1280);
                Size landscape720 = WindowLayout.OrientationViewport(new Size(857, 432), new Size(780, 410), true, 1280);
                Require(portrait720.Width <= 410 && portrait720.Height <= 780);
                Require(Math.Abs(portrait720.Width / (double)portrait720.Height - 720.0 / 1280.0) < 0.003);
                Require(landscape720.Width <= 780 && landscape720.Height <= 410);
                Require(Math.Abs(landscape720.Width / (double)landscape720.Height - 1280.0 / 720.0) < 0.003);
                Size shortWorkArea = WindowLayout.OrientationViewport(new Size(432, 857), new Size(430, 650), false, 1920);
                Require(shortWorkArea.Width <= 430 && shortWorkArea.Height <= 650);
                Require(Math.Abs(shortWorkArea.Width / (double)shortWorkArea.Height - 1080.0 / 1920.0) < 0.003);
            });
            test("new_windows_without_saved_bounds_start_staggered_and_visible", delegate {
                var work = new Rectangle(0, 0, 1920, 1080); var size = new Size(410, 820);
                Rectangle firstBounds = WindowLayout.InitialWindowBounds(work, size, 0);
                Rectangle secondBounds = WindowLayout.InitialWindowBounds(work, size, 1);
                Require(work.Contains(firstBounds) && work.Contains(secondBounds));
                Require(firstBounds.Size == size && secondBounds.Size == size);
                Require(firstBounds.Location != secondBounds.Location);
            });
            test("horizontal_arrangement_touches_and_top_aligns_with_independent_sizes", delegate {
                var sizes = new List<Size> { new Size(410, 820), new Size(390, 760), new Size(430, 850) };
                var bounds = WindowLayout.ArrangeHorizontal(sizes, new Point(100, 40));
                Require(bounds.Count == 3 && bounds[0].Top == 40 && bounds[1].Top == 40 && bounds[2].Top == 40);
                Require(bounds[0].Right == bounds[1].Left && bounds[1].Right == bounds[2].Left);
                Require(bounds[0].Size == sizes[0] && bounds[1].Size == sizes[1] && bounds[2].Size == sizes[2]);
                var moved = bounds.Select(r => new Rectangle(r.X + 50, r.Y + 30, r.Width, r.Height)).ToList();
                for (int i = 0; i < bounds.Count; i++) Require(moved[i].Location == new Point(bounds[i].X + 50, bounds[i].Y + 30));
            });
            test("arrangement_frame_insets_produce_exact_visible_adjacency", delegate {
                var insetsA = new Padding(7, 6, 7, 6); var insetsB = new Padding(7, 6, 7, 6);
                var visible = WindowLayout.ArrangeHorizontal(new List<Size> { new Size(382, 788), new Size(382, 788) }, new Point(10, 10));
                Rectangle outerA = WindowLayout.OuterFrame(visible[0], insetsA);
                Rectangle outerB = WindowLayout.OuterFrame(visible[1], insetsB);
                Rectangle actualA = WindowLayout.VisibleFrame(outerA, insetsA);
                Rectangle actualB = WindowLayout.VisibleFrame(outerB, insetsB);
                Require(actualA.Right == actualB.Left && actualA.Top == actualB.Top);
                Require(actualA == visible[0] && actualB == visible[1]);
            });
            test("horizontal_arrangement_handles_empty_and_nonpositive_sizes", delegate {
                Require(WindowLayout.ArrangeHorizontal(new List<Size>(), new Point(0, 0)).Count == 0);
                var bounds = WindowLayout.ArrangeHorizontal(new List<Size> { Size.Empty, new Size(-5, -8), new Size(300, 400) }, new Point(25, 15));
                Require(bounds.Count == 3 && bounds[0].Size == new Size(1, 1) && bounds[1].Size == new Size(1, 1));
                Require(bounds[0].Right == bounds[1].Left && bounds[1].Right == bounds[2].Left);
                Require(bounds[0].Top == bounds[1].Top && bounds[1].Top == bounds[2].Top);
            });
            test("arrangement_resize_preserves_pre_arrangement_restore_position", delegate {
                Rectangle original = new Rectangle(215, 95, 410, 820);
                Rectangle changed = WindowLayout.ResizePreservingPosition(original, new Size(500, 700));
                Require(changed == new Rectangle(215, 95, 500, 700));
            });
            test("arrangement_group_move_translates_every_window_equally", delegate {
                var bounds = new List<Rectangle> { new Rectangle(100, 40, 410, 820), new Rectangle(510, 40, 390, 760), new Rectangle(900, 40, 430, 850) };
                var moved = WindowLayout.TranslateWindows(bounds, -35, 22);
                Require(moved.Count == 3);
                for (int i = 0; i < bounds.Count; i++) Require(moved[i] == new Rectangle(bounds[i].X - 35, bounds[i].Y + 22, bounds[i].Width, bounds[i].Height));
                Require(moved[0].Right == moved[1].Left && moved[1].Right == moved[2].Left);
                Require(moved[0].Top == moved[1].Top && moved[1].Top == moved[2].Top);
                var draggedPastNeighbor = WindowLayout.TranslateWindows(bounds, 650, 0);
                Require(draggedPastNeighbor[0].Right == draggedPastNeighbor[1].Left && draggedPastNeighbor[1].Right == draggedPastNeighbor[2].Left);
                Require(draggedPastNeighbor[0].Left < draggedPastNeighbor[1].Left && draggedPastNeighbor[1].Left < draggedPastNeighbor[2].Left);
            });
            test("arrangement_resize_reflows_following_windows_and_keeps_sizes", delegate {
                var bounds = new List<Rectangle> { new Rectangle(100, 40, 410, 820), new Rectangle(510, 40, 390, 760), new Rectangle(900, 40, 430, 850) };
                var resized = WindowLayout.ReflowAfterResize(bounds, 1, new Rectangle(510, 40, 500, 700));
                Require(resized[0] == bounds[0]);
                Require(resized[1] == new Rectangle(510, 40, 500, 700));
                Require(resized[2] == new Rectangle(1010, 40, 430, 850));
                var middleResizedFromLeft = WindowLayout.ReflowAfterResize(bounds, 1, new Rectangle(480, 20, 450, 700));
                Require(middleResizedFromLeft[1] == new Rectangle(bounds[0].Right, bounds[0].Top, 450, 700));
                Require(middleResizedFromLeft[2].Left == middleResizedFromLeft[1].Right && middleResizedFromLeft[2].Top == bounds[0].Top);
                var firstResizedFromTop = WindowLayout.ReflowAfterResize(bounds, 0, new Rectangle(100, 60, 430, 800));
                Require(firstResizedFromTop[0].Top == 60 && firstResizedFromTop[1].Top == 60 && firstResizedFromTop[2].Top == 60);
                bool rejected = false; try { WindowLayout.ReflowAfterResize(bounds, 3, bounds[0]); } catch (ArgumentOutOfRangeException) { rejected = true; }
                Require(rejected);
            });
            test("arranged_windows_cannot_maximize_and_break_group", delegate {
                Require(!WindowLayout.CanMaximizeWhileArranged(true));
                Require(WindowLayout.CanMaximizeWhileArranged(false));
            });
            test("tile_windows_fit_and_do_not_overlap", delegate {
                var work = new Rectangle(0, 0, 1920, 1080); var cells = WindowLayout.Tile(4, work); Require(cells.Count == 4);
                for (int i = 0; i < cells.Count; i++) { Require(work.Contains(cells[i])); for (int j = i + 1; j < cells.Count; j++) Require(!cells[i].IntersectsWith(cells[j])); }
                Rectangle tile = WindowLayout.TileBounds(cells[0]); Require(work.Contains(tile));
                Require(tile.Width <= cells[0].Width && tile.Height <= cells[0].Height);
                Rectangle restored = WindowLayout.Visible(new Rectangle(120, 80, 600, 900), work);
                Require(restored == new Rectangle(120, 80, 600, 900));
                Require(WindowLayout.Tile(1, work)[0] == work);
            });
            test("configuration_backup_recovery_retains_profile", delegate {
                TestConfigRecovery(root, "bad", "not json");
            });
            test("configuration_missing_primary_restores_legacy_backup_verbatim", delegate { TestConfigRecovery(root, "missing", null); });
            test("configuration_invalid_structure_does_not_invent_identity", delegate {
                TestConfigRecovery(root, "shape", "{}");
                TestConfigRecovery(root, "noid", "{\"Accounts\":[{\"Name\":\"orphan\"}]}");
                TestConfigRecovery(root, "type", "{\"Accounts\":[],\"Version\":\"bad\"}");
            });
            test("configuration_first_start_persists_one_stable_profile", delegate {
                var fresh = new Storage(Path.Combine(root, "c0")); Require(!fresh.Load());
                string id = fresh.Config.Accounts.Single().Id;
                Require(File.Exists(fresh.ConfigFile) && fresh.Config.SelectedId == id);
                var restart = new Storage(fresh.Root); Require(!restart.Load());
                Require(restart.Config.Accounts.Single().Id == id && !File.Exists(fresh.ConfigFile + ".bak"));
            });
            test("configuration_save_comparison_ignores_key_order_not_account_order_or_edits", delegate {
                const string a = "{\"Version\":1,\"Accounts\":[{\"Id\":\"a\",\"Zoom\":1},{\"Id\":\"b\"}]}";
                const string b = "{\"Accounts\":[{\"Zoom\":1,\"Id\":\"a\"},{\"Id\":\"b\"}],\"Version\":1}";
                Require(Storage.SameModel(a, b));
                Require(!Storage.SameModel(a, b.Replace("\"Zoom\":1", "\"Zoom\":2")));
                Require(!Storage.SameModel(a, "{\"Accounts\":[{\"Id\":\"b\"},{\"Id\":\"a\",\"Zoom\":1}],\"Version\":1}"));
            });
            test("configuration_legacy_primary_and_backup_unchanged_on_open_and_noop_save", delegate {
                var store = new Storage(Path.Combine(root, "c1")); string path = store.ConfigFile;
                byte[] other = Encoding.UTF8.GetBytes("unrelated backup sentinel");
                File.WriteAllBytes(path, LegacyBytes()); File.WriteAllBytes(path + ".bak", other);
                File.SetLastWriteTimeUtc(path, new DateTime(2012, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                DateTime stamp = File.GetLastWriteTimeUtc(path);
                using (File.OpenRead(path)) // Read permitted; replacement must fail.
                {
                    Require(!store.Load() && store.Config.SelectedId == LegacyId && store.Config.BossKeyVirtualKey == (uint)Keys.H);
                    store.Config.SelectedId = store.Config.Accounts.Single().Id; store.Save();
                }
                Require(File.GetLastWriteTimeUtc(path) == stamp && File.ReadAllBytes(path).SequenceEqual(LegacyBytes()));
                Require(File.ReadAllBytes(path + ".bak").SequenceEqual(other));
                store.Config.Accounts[0].Name = "edited";
                using (File.OpenRead(path)) RequireStorageFailure(delegate { store.Save(); });
                store.Save(); // A failed commit must not advance the no-change cache.
                var restart = new Storage(store.Root); Require(!restart.Load() && restart.Config.Accounts.Single().Name == "edited");
                Require(File.ReadAllBytes(path + ".bak").SequenceEqual(LegacyBytes()));
                File.WriteAllText(path, "damaged after load"); restart.Config.Accounts[0].Name = "edited again"; restart.Save();
                Require(File.ReadAllBytes(path + ".bak").SequenceEqual(LegacyBytes()));
                Require(File.ReadAllText(Directory.GetFiles(store.Root, "settings.json.damaged-*").Single()) == "damaged after load");
            });
            test("configuration_both_invalid_preserve_evidence_and_restart_cleanly", delegate {
                var store = new Storage(Path.Combine(root, "c2")); string path = store.ConfigFile;
                File.WriteAllText(path, "bad primary"); File.WriteAllText(path + ".bak", "bad backup");
                Require(store.Load()); string id = store.Config.Accounts.Single().Id;
                Require(File.ReadAllText(Directory.GetFiles(store.Root, "settings.json.damaged-*").Single()) == "bad primary");
                Require(File.ReadAllText(path + ".bak") == "bad backup");
                var restart = new Storage(store.Root); Require(!restart.Load() && restart.Config.SelectedId == id);
            });
            test("configuration_inaccessible_inputs_never_trigger_destructive_repair", delegate {
                var store = new Storage(Path.Combine(root, "c3")); string path = store.ConfigFile;
                File.WriteAllBytes(path + ".bak", LegacyBytes());
                Directory.CreateDirectory(path); // Opening a directory as a file is access denied on Windows.
                RequireStorageFailure(delegate { store.Load(); });
                Require(Directory.Exists(path)); Directory.Delete(path);
                using (File.Open(path + ".bak", FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    RequireStorageFailure(delegate { store.Load(); }); Require(!File.Exists(path));
                    File.WriteAllText(path, "bad primary"); RequireStorageFailure(delegate { store.Load(); });
                }
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) RequireStorageFailure(delegate { store.Load(); });
                using (File.OpenRead(path)) RequireStorageFailure(delegate { store.Load(); }); // Both readable; restore cannot replace primary.
                Require(File.ReadAllText(path) == "bad primary" && File.ReadAllBytes(path + ".bak").SequenceEqual(LegacyBytes()));
                Require(Directory.GetFiles(store.Root).Length == 2);
            });
            test("adapter_embedded_and_safe_guarded", delegate {
                string script = MainWindow.LoadAdapter(); Require(script.Contains("__ucClient") && script.Contains("uphone.wo-adv.cn") && script.Contains("window.top"));
                Require(script.Contains("safeRefresh: false"));
                Require(script.Contains("phoneConnected: onPhone ? true : null"));
            });
            test("topmost_preference_persists_per_account", delegate {
                first.Topmost = true; second.Topmost = false; storage.Save();
                var round = new Storage(root); round.Load();
                Require(round.Config.Accounts[0].Topmost && !round.Config.Accounts[1].Topmost);
            });
            test("adapter_reports_navigation_area_for_bottom-gap-diagnosis", delegate {
                string script = MainWindow.LoadAdapter();
                Require(script.Contains("navigationArea") && script.Contains("nav-wrap") && script.Contains("documentBottomInset") && script.Contains("paddingBottom") && script.Contains("marginBottom"));
            });
            test("new_document_orientation_seed_is_current_and_origin_guarded", delegate {
                foreach (bool landscape in new[] { false, true })
                {
                    string script = MainWindow.LoadAdapter(landscape);
                    int guard = script.IndexOf("if(window.top!==window||location.origin!=='https://uphone.wo-adv.cn')return;", StringComparison.Ordinal);
                    int seed = script.IndexOf("window.__ucClientOrientationDefault='" + (landscape ? "landscape" : "portrait") + "';", StringComparison.Ordinal);
                    int adapter = script.IndexOf("var nativeOrientation", StringComparison.Ordinal);
                    Require(guard >= 0 && seed > guard && adapter > seed);
                }
            });
            test("orientation_facade_is_account_selected_and_not_window_inferred", delegate {
                string script = MainWindow.LoadAdapter();
                Require(script.Contains("window.__ucClientOrientationDefault === 'landscape'"));
                Require(script.Contains("setOrientation: function (landscape)"));
                Require(script.Contains("orientationFacade.dispatchEvent(new Event('change'))"));
                Require(script.Contains("playerControls: playerControls"));
                Require(!script.Contains("window.innerWidth > window.innerHeight ? 'landscape-primary'"));
            });
            test("visibility_keepalive_guard_only_wraps_wap_exit_handler", delegate {
                string script = MainWindow.LoadAdapter();
                Require(script.Contains("visibilityWrappers") && script.Contains("backgroundTimer") && script.Contains("showHighPopup"));
                Require(script.Contains("keepalive: visibilityPatchInstalled && visibilityGuardInstalled"));
                Require(script.Contains("if (enabled && hiddenExitTimer !== null)"));
                Require(script.Contains("Number(delay) === 30000") && script.Contains("localStorage.getItem(keepaliveKey) === '1'"));
                Require(script.Contains("removeEventListener") && script.Contains("previousTimeout.apply"));
            });
            test("remote_resolution_uses_verified_visible_page_options", delegate {
                string script = MainWindow.LoadAdapter();
                Require(script.Contains("remoteResolution: onPhone && remoteResolution"));
                Require(script.Contains("云机设置") && script.Contains("自适应屏幕") && script.Contains("720x1280") && script.Contains("1080x1920"));
                Require(script.Contains("switch-select") && script.Contains("location.hash"));
            });
            test("remote_resolution_uses_official_route_and_presets", delegate {
                string script = MainWindow.LoadAdapter();
                Require(script.Contains("setResolution: function (height)"));
                Require(script.Contains("720x1280") && script.Contains("1080x1920") && script.Contains("resetPhysicalResolution") == false);
                Require(script.Contains("location.hash") && script.Contains(".video-wrap"));
            });
            test("orientation_state_is_per_account_and_defaults_portrait", delegate {
                first.Landscape = true; second.Landscape = false;
                Require(first.Landscape && !second.Landscape);
                var round = new Storage(root); round.Load();
                Require(round.Config.Accounts[0].Landscape && !round.Config.Accounts[1].Landscape);
            });
            try { Directory.Delete(root, true); } catch { }
            try
            {
                string digest;
                using (var file = File.OpenRead(typeof(SelfTest).Assembly.Location))
                using (var sha = System.Security.Cryptography.SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                string json = Storage.Json.Serialize(new { passed = passed, networkUsed = false, results = results, executableSHA256 = digest, runUtc = runUtc });
                if (!String.IsNullOrEmpty(output)) File.WriteAllText(Path.GetFullPath(output), json, Encoding.UTF8); else Console.WriteLine(json);
            }
            catch { return 2; }
            return passed ? 0 : 1;
        }
        private const string LegacyId = "11111111111111111111111111111111";
        private static byte[] LegacyBytes()
        {
            // Unknown field and whitespace make any accidental reserialization observable.
            return Encoding.UTF8.GetBytes("{ \"Accounts\": [{\"Id\":\"" + LegacyId + "\",\"Name\":\"legacy\",\"StorageMode\":\"isolated\"}],\"extra\":37 }\r\n");
        }
        private static void TestConfigRecovery(string root, string name, string bad)
        {
            var store = new Storage(Path.Combine(root, name)); string path = store.ConfigFile;
            byte[] legacy = LegacyBytes(); File.WriteAllBytes(path + ".bak", legacy);
            if (bad != null) File.WriteAllText(path, bad);
            using (File.OpenRead(path + ".bak"))
            {
                Require(store.Load() && store.Config.SelectedId == LegacyId && store.Config.Accounts.Single().StorageMode == "isolated");
                store.Save();
                var restart = new Storage(store.Root); Require(!restart.Load() && restart.Config.SelectedId == LegacyId);
            }
            Require(File.ReadAllBytes(path).SequenceEqual(legacy) && File.ReadAllBytes(path + ".bak").SequenceEqual(legacy));
            string[] damaged = Directory.GetFiles(store.Root, "settings.json.damaged-*");
            if (bad == null) Require(damaged.Length == 0); else Require(File.ReadAllText(damaged.Single()) == bad);
        }
        private static void RequireStorageFailure(Action operation)
        {
            try { operation(); } catch (IOException) { return; } catch (UnauthorizedAccessException) { return; }
            throw new InvalidOperationException();
        }
        private static void Require(bool value) { if (!value) throw new InvalidOperationException(); }
    }
}
