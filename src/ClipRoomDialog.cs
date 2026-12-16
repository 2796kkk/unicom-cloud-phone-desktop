using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace UnicomPhoneClient
{
    // Owned by one menu item (one main window). No account data or shared room cache.
    internal sealed class ClipRoomSession
    {
        internal const string Home = "https://88.5aos.com/";
        private const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        internal string Room { get; private set; }

        internal ClipRoomSession()
        {
            var bytes = new byte[10];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var chars = new char[bytes.Length];
            for (int i = 0; i < chars.Length; i++) chars[i] = Alphabet[bytes[i] & 31];
            Room = new string(chars); // 10 base32 characters, 50 random bits.
        }

        internal static bool TryGetUrl(string room, out string url)
        {
            url = null;
            if (String.IsNullOrEmpty(room) || room.Length > 64) return false;
            for (int i = 0; i < room.Length; i++)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(room, i);
                if (Char.IsWhiteSpace(room, i) || category == UnicodeCategory.Control ||
                    category == UnicodeCategory.Format || category == UnicodeCategory.Surrogate) return false;
                if (Char.IsHighSurrogate(room[i])) i++; // Valid pair; unpaired units were rejected above.
            }
            url = Home + "?room=" + Uri.EscapeDataString(room);
            return true;
        }

        internal bool Open(string room, Action<string> launch)
        {
            string url;
            if (!TryGetUrl(room, out url)) return false;
            launch(url);
            Room = room;
            return true;
        }

        internal static bool TryGetCloudLaunchUrl(string room, out string url)
        {
            if (!TryGetUrl(room, out url)) return false;
            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) || parsed.Scheme != Uri.UriSchemeHttps ||
                !String.Equals(parsed.Host, "88.5aos.com", StringComparison.OrdinalIgnoreCase) ||
                parsed.AbsolutePath != "/" || parsed.Fragment.Length != 0) { url = null; return false; }
            return true;
        }
    }

    internal sealed class ClipRoomDialog : Form
    {
        internal static ToolStripMenuItem CreateMenuItem(Form owner)
        {
            return CreateMenuItem(owner, new ClipRoomSession(), null);
        }

        internal static ToolStripMenuItem CreateMenuItem(Form owner, ClipRoomSession session, Func<string, System.Threading.Tasks.Task> openOnCloud)
        {
            if (session == null) throw new ArgumentNullException("session");
            return new ToolStripMenuItem("临时剪贴房间…", null, delegate
            {
                using (var dialog = new ClipRoomDialog(session, openOnCloud)) dialog.ShowDialog(owner);
            });
        }

        private static Label Note(string text)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(450, 0),
                Margin = new Padding(0, 4, 0, 4), UseMnemonic = false };
        }

        private ClipRoomDialog(ClipRoomSession session, Func<string, System.Threading.Tasks.Task> openOnCloud)
        {
            Text = "临时剪贴房间 · GhostSync";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Font;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var panel = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14) };
            Controls.Add(panel);
            panel.Controls.Add(Note("房间号（此窗口随机生成，也可输入对方的已有房号）"));
            var room = new TextBox { Width = 450, Text = session.Room, AccessibleName = "房间号" };
            panel.Controls.Add(room);
            panel.Controls.Add(Note("1. 电脑端和当前云机各点一个打开按钮。云机打开只调用官方播放器的固定网址打开功能，不读取剪贴板，也不调用输入接口。"));
            panel.Controls.Add(Note("2. 若云机打开能力未确认或执行失败，请在云机浏览器手输 88.5aos.com；若没有房间入口，再手动输入下方完整网址。两端房号须一致。"));
            var address = new TextBox { Width = 450, ReadOnly = true, AccessibleName = "云手机端完整网址" };
            panel.Controls.Add(address);
            panel.Controls.Add(Note("3. 两端点“进入房间”。在一端的“文本框 1”粘贴，等另一端同一格显示文字后点“复制”，再回目标应用粘贴。反向操作相同。接收格仍是旧内容时，点网页顶部的“强制同步”，确认更新后再复制。关闭此对话框不会换房号。"));
            panel.Controls.Add(Note("不要使用固定公开号。知道房号的人可能进入；没有端到端加密保证，勿传密码、验证码或 Token。客户端不读取剪贴板、不上传或保存房号；外部浏览器可能保留历史。"));
            panel.Controls.Add(Note("本站可用性及支持的房号以实际页面为准。本工具仅接受 1–64 个 UTF-16 单元，不含空白、控制字符或格式字符。"));
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var open = new Button { Text = "在电脑浏览器打开", AutoSize = true };
            var cloud = new Button { Text = "在当前云机打开", AutoSize = true, Enabled = openOnCloud != null };
            var close = new Button { Text = "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(open);
            buttons.Controls.Add(cloud);
            buttons.Controls.Add(close);
            panel.Controls.Add(buttons);
            CancelButton = close;
            EventHandler preview = delegate
            {
                string url;
                open.Enabled = ClipRoomSession.TryGetUrl(room.Text, out url);
                address.Text = url ?? "房号无效，请按下方提示修改。";
            };
            room.TextChanged += preview;
            preview(null, EventArgs.Empty);
            open.Click += delegate
            {
                try
                {
                    session.Open(room.Text, delegate(string url)
                    {
                        using (Process browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }
                    });
                }
                catch (Win32Exception) { ShowLaunchError(); }
                catch (InvalidOperationException) { ShowLaunchError(); }
            };
            cloud.Click += async delegate
            {
                string url;
                if (!ClipRoomSession.TryGetCloudLaunchUrl(room.Text, out url)) { ShowInvalidRoom(); return; }
                try
                {
                    string selectedRoom = room.Text;
                    Hide(); // Return activation to the player before the host checks foreground ownership.
                    await System.Threading.Tasks.Task.Yield();
                    await openOnCloud(selectedRoom);
                    session.Open(selectedRoom, delegate { });
                    Close();
                }
                catch (InvalidOperationException) { ShowLaunchError(); Show(); }
            };
        }

        private void ShowInvalidRoom()
        {
            MessageBox.Show(this, "房间号无效，未向云机发送任何网址。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ShowLaunchError()
        {
            MessageBox.Show(this, "未能启动系统默认浏览器。请手动打开上方完整网址。", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
