using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace UnicomPhoneClient
{
    internal sealed class TextPrompt
    {
        internal static string Ask(IWin32Window owner, string title, string prompt, string initial, bool password)
        {
            using (var form = new Form())
            using (var label = new Label())
            using (var field = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                form.Text = title; form.FormBorderStyle = FormBorderStyle.FixedDialog; form.StartPosition = FormStartPosition.CenterParent;
                form.ClientSize = new Size(380, 112); form.MinimizeBox = false; form.MaximizeBox = false; form.ShowInTaskbar = false;
                label.Text = prompt; label.SetBounds(12, 12, 350, 22);
                field.Text = initial ?? ""; field.UseSystemPasswordChar = password; field.SetBounds(12, 38, 350, 24);
                ok.Text = "确定"; ok.DialogResult = DialogResult.OK; ok.SetBounds(198, 76, 78, 26);
                cancel.Text = "取消"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(284, 76, 78, 26);
                form.Controls.AddRange(new Control[] { label, field, ok, cancel }); form.AcceptButton = ok; form.CancelButton = cancel;
                UiTheme.Apply(form, ok);
                if (form.ShowDialog(owner) != DialogResult.OK) return null;
                return field.Text;
            }
        }
    }
    internal sealed class IntervalDialog : Form
    {
        private readonly NumericUpDown refresh = new NumericUpDown();
        internal int RefreshMinutes { get { return (int)refresh.Value; } }
        internal IntervalDialog(int refreshMinutes)
        {
            Text = "定时刷新间隔"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(370, 126); MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            var label = new Label { Text = "断开状态下刷新间隔（分钟）", Left = 14, Top = 18, Width = 210 };
            refresh.SetBounds(235, 14, 110, 26); refresh.Minimum = 1; refresh.Maximum = 1440; refresh.Increment = 5; refresh.Value = Math.Max(1, Math.Min(1440, refreshMinutes));
            var note = new Label { Text = "正在观看或连接状态不明时不会刷新页面。", Left = 14, Top = 50, Width = 340, Height = 22 };
            var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Left = 176, Top = 84, Width = 78 };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = 262, Top = 84, Width = 78 };
            Controls.AddRange(new Control[] { label, refresh, note, ok, cancel }); AcceptButton = ok; CancelButton = cancel;
            UiTheme.Apply(this, ok);
        }
    }
    internal sealed class BossHotkeyDialog : Form
    {
        private readonly Label chord;
        private uint modifiers;
        private uint key;
        private bool capturing;
        internal uint Modifiers { get { return modifiers; } }
        internal uint VirtualKey { get { return key; } }
        internal BossHotkeyDialog(uint currentModifiers, uint currentKey)
        {
            Text = "老板键设置"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(390, 160); MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false; KeyPreview = true;
            modifiers = currentModifiers; key = currentKey;
            var note = new Label { Left = 14, Top = 14, Width = 360, Height = 40, Text = "点击下方区域后按下快捷键组合（至少包含 Ctrl、Alt 或 Shift）。再次按下将显示/隐藏客户端窗口，不改变后台保活设置。" };
            chord = new Label { Left = 14, Top = 60, Width = 360, Height = 34, BorderStyle = BorderStyle.FixedSingle, TextAlign = ContentAlignment.MiddleCenter, TabStop = true };
            UpdateChord();
            chord.Click += delegate { capturing = true; chord.Text = "请按下快捷键组合…"; Focus(); };
            KeyDown += CaptureKey;
            var ok = new Button { Text = "确定", Left = 202, Top = 116, Width = 78, Height = 28 };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = 288, Top = 116, Width = 78, Height = 28 };
            ok.Click += delegate
            {
                if (!BossHotkey.IsValid(modifiers, key)) { MessageBox.Show(this, "请选择至少包含一个修饰键的有效组合。", "快捷键无效", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                DialogResult = DialogResult.OK; Close();
            };
            Controls.AddRange(new Control[] { note, chord, ok, cancel }); AcceptButton = ok; CancelButton = cancel;
            UiTheme.Apply(this, ok);
        }
        private void CaptureKey(object sender, KeyEventArgs e)
        {
            if (!capturing) return;
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) { e.SuppressKeyPress = true; return; }
            uint mods = 0;
            if ((Control.ModifierKeys & Keys.Control) != 0) mods |= BossHotkey.ModControl;
            if ((Control.ModifierKeys & Keys.Alt) != 0) mods |= BossHotkey.ModAlt;
            if ((Control.ModifierKeys & Keys.Shift) != 0) mods |= BossHotkey.ModShift;
            if ((Control.ModifierKeys & Keys.LWin) != 0 || (Control.ModifierKeys & Keys.RWin) != 0) mods |= BossHotkey.ModWin;
            if (BossHotkey.IsValid(mods, (uint)e.KeyCode)) { modifiers = mods; key = (uint)e.KeyCode; UpdateChord(); }
            e.SuppressKeyPress = true; e.Handled = true;
        }
        private void UpdateChord() { chord.Text = BossHotkey.Format(modifiers, key); }
    }
    internal static class TokenInput
    {
        internal static bool TryNormalize(string input, out string token, out string message)
        {
            token = null;
            message = null;
            if (String.IsNullOrWhiteSpace(input)) { message = "请粘贴 Token 内容。"; return false; }
            string value = input.Trim().Trim('\uFEFF');
            if (value.Length > 65536) { message = "粘贴内容超过 64 KB 限制。"; return false; }
            if (value.Any(c => Char.IsControl(c) && !Char.IsWhiteSpace(c))) { message = "内容含有不可见控制字符；请重新复制 Token。"; return false; }
            if (value.StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    var root = Storage.Json.DeserializeObject(value) as Dictionary<string, object>;
                    string extracted;
                    if (root == null || !TryFindToken(root, out extracted))
                    { message = "JSON 中未找到字符串 token、access_token 或 accessToken 字段。"; return false; }
                    value = extracted;
                }
                catch
                {
                    message = "JSON 无法解析；请粘贴 JWT 原文或包含 token/access_token 字段的 JSON。"; return false;
                }
            }
            value = value.Trim().Trim('\uFEFF');
            if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) value = value.Substring(7).Trim();
            value = String.Concat(value.Where(c => !Char.IsWhiteSpace(c)));
            if (value.Length == 0 || value.Length > 32768) { message = "提取出的 Token 为空或超过 32 KB 限制。"; return false; }
            string[] parts = value.Split('.');
            if (parts.Length != 3 || parts.Any(String.IsNullOrWhiteSpace))
            { message = "Token 不是三段式 JWT。请确认复制的是完整 Token，而不是账号信息或整段网页文本。"; return false; }
            try
            {
                DecodeBase64Url(parts[0]);
                string payloadJson = Encoding.UTF8.GetString(DecodeBase64Url(parts[1]));
                var claims = Storage.Json.DeserializeObject(payloadJson) as Dictionary<string, object>;
                if (claims == null) { message = "JWT 内容段不是有效的 JSON 对象。"; return false; }
                DecodeBase64Url(parts[2]);
            }
            catch
            {
                message = "JWT 编码不完整或格式错误；请重新复制完整 Token。"; return false;
            }
            token = value;
            return true;
        }
        private static bool TryFindToken(Dictionary<string, object> root, out string token)
        {
            token = null;
            string[] keys = { "token", "access_token", "accessToken" };
            foreach (string key in keys)
            {
                object value;
                if (root.TryGetValue(key, out value) && value is string && !String.IsNullOrWhiteSpace((string)value))
                { token = (string)value; return true; }
            }
            foreach (string wrapper in new[] { "data", "result", "credentials" })
            {
                object nested;
                var nestedObject = root.TryGetValue(wrapper, out nested) ? nested as Dictionary<string, object> : null;
                if (nestedObject != null && TryFindToken(nestedObject, out token)) return true;
            }
            return false;
        }
        private static byte[] DecodeBase64Url(string value)
        {
            string decoded = value.Replace('-', '+').Replace('_', '/');
            decoded = decoded.PadRight(decoded.Length + ((4 - decoded.Length % 4) % 4), '=');
            return Convert.FromBase64String(decoded);
        }
    }
    internal sealed class TokenDialog : Form
    {
        private readonly TextBox field = new TextBox();
        private readonly Storage store;
        private readonly Account account;
        private readonly bool readOnly;
        internal string Token { get { return field.Text; } }
        internal string NormalizedToken { get; private set; }
        internal string ValidationMessage { get; private set; }
        internal TokenDialog(Storage store, Account account, bool readOnly, string token)
        {
            this.store = store; this.account = account; this.readOnly = readOnly;
            Text = readOnly ? "导出 Token" : "导入 Token"; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 190); MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            var note = new Label { Left = 14, Top = 12, Width = 490, Height = 42, Text = readOnly ? "查看不会写入保险库。复制后请妥善保管剪贴板内容；关闭窗口不会清空剪贴板。" : "Token 只会在站点适配器确认支持时提交。输入内容不写入日志或配置文件。" };
            field.Left = 14; field.Top = 58; field.Width = 490; field.Height = 72; field.Multiline = true; field.ScrollBars = ScrollBars.Vertical;
            field.UseSystemPasswordChar = !readOnly; field.ReadOnly = readOnly; field.Text = token ?? "";
            var load = new Button { Text = "从加密保险库载入", Left = 14, Top = 140, Width = 140, Height = 28 };
            load.Click += delegate { try { field.Text = store.LoadToken(account); } catch { MessageBox.Show(this, "当前 Windows 用户无法解密此账号的 Token 副本。", "读取失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); } };
            var save = new Button { Text = "保存到加密保险库", Left = 160, Top = 140, Width = 140, Height = 28 };
            save.Click += delegate
            {
                string parsed;
                if (!TryReadToken(out parsed)) return;
                try { store.SaveToken(account, parsed); MessageBox.Show(this, "Token 已使用当前 Windows 用户的 DPAPI 加密保存。保险库本身不代表站点支持自动登录。", "已加密保存", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                catch { MessageBox.Show(this, "加密保存失败；内容未写入明文文件。", "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            var close = new Button { Text = readOnly ? "关闭" : "取消", Left = 426, Top = 140, Width = 78, Height = 28, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { note, field, load, save, close }); CancelButton = close;
            if (readOnly)
            {
                var copy = new Button { Text = "复制", Left = 340, Top = 140, Width = 78, Height = 28 };
                copy.Click += delegate { try { Clipboard.SetText(field.Text); } catch { MessageBox.Show(this, "无法访问剪贴板。", "复制失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); } };
                Controls.Add(copy); load.Visible = false; save.Visible = false;
            }
            else
            {
                var submit = new Button { Text = "提交", Left = 340, Top = 140, Width = 78, Height = 28 };
                submit.Click += delegate
                {
                    string parsed;
                    if (!TryReadToken(out parsed)) return;
                    NormalizedToken = parsed;
                    DialogResult = DialogResult.OK;
                    Close();
                };
                Controls.Add(submit); AcceptButton = submit;
            }
            FormClosed += delegate { field.Clear(); };
            UiTheme.Apply(this, readOnly ? null : Controls[Controls.Count - 1] as Button);
        }
        private bool TryReadToken(out string parsed)
        {
            string message;
            bool valid = TokenInput.TryNormalize(field.Text, out parsed, out message);
            ValidationMessage = message;
            if (!valid) MessageBox.Show(this, message, "Token 格式检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return valid;
        }
    }
}
