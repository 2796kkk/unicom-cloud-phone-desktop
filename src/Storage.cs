using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace UnicomPhoneClient
{
    internal sealed class Account
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool Keepalive { get; set; }
        public bool AutoRefresh { get; set; }
        public int RefreshMinutes { get; set; }
        public int RemoteResolution { get; set; }
        public bool Landscape { get; set; }
        public double Zoom { get; set; }
        public bool Topmost { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public bool HasPosition { get; set; }
        public string StorageMode { get; set; }
        public Account()
        {
            Id = Guid.NewGuid().ToString("N"); Name = "账号";
            Keepalive = false; AutoRefresh = false;
            RefreshMinutes = 30; RemoteResolution = -1; Landscape = false; Zoom = 1; Width = 410; Height = 810;
            StorageMode = "named";
        }
        public override string ToString() { return Name; }
    }
    internal sealed class Configuration
    {
        public int Version { get; set; }
        public string SelectedId { get; set; }
        public List<Account> Accounts { get; set; }
        public uint BossKeyModifiers { get; set; }
        public uint BossKeyVirtualKey { get; set; }
        public bool ArrangementEnabled { get; set; }
        public int ArrangementWidth { get; set; }
        public int ArrangementHeight { get; set; }
        public Configuration() { Version = 1; Accounts = new List<Account>(); BossKeyModifiers = 0x0003; BossKeyVirtualKey = 0x48; ArrangementWidth = 1; ArrangementHeight = 1; }
    }
    internal sealed class Storage
    {
        internal readonly string Root;
        internal Configuration Config;
        private string savedModel;
        internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
        internal string ConfigFile { get { return Path.Combine(Root, "settings.json"); } }
        internal Storage(string root) { Root = root; Directory.CreateDirectory(Root); }
        internal static string DefaultRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UnicomPhoneClient"); } }
        internal bool Load()
        {
            Configuration config; byte[] source;
            InputState primary = ReadConfig(ConfigFile, out config, out source);
            InputState backup = InputState.Missing;
            if (primary != InputState.Valid)
                backup = ReadConfig(ConfigFile + ".bak", out config, out source);
            if (config == null) config = new Configuration();
            bool newAccount = config.Accounts.Count == 0;
            if (newAccount) config.Accounts.Add(new Account { Name = "账号 1" });
            if (!config.Accounts.Any(a => a.Id == config.SelectedId)) config.SelectedId = config.Accounts[0].Id;
            if (!BossHotkey.IsValid(config.BossKeyModifiers, config.BossKeyVirtualKey)) { config.BossKeyModifiers = 0x0003; config.BossKeyVirtualKey = 0x48; }
            config.ArrangementWidth = Math.Max(1, Math.Min(20000, config.ArrangementWidth));
            config.ArrangementHeight = Math.Max(1, Math.Min(10000, config.ArrangementHeight));

            // Only a newly allocated identity must be persisted. Otherwise restore the
            // validated backup verbatim (including legacy/unknown fields), or do no I/O.
            string model = Json.Serialize(config);
            if (newAccount || primary != InputState.Valid)
            {
                byte[] data = newAccount ? Encoding.UTF8.GetBytes(model) : source;
                CommitConfig(data, primary, false);
            }
            Config = config; savedModel = model;
            return primary == InputState.Invalid || backup != InputState.Missing;
        }
        private enum InputState { Missing, Invalid, Valid }
        private static InputState ReadConfig(string path, out Configuration config, out byte[] source)
        {
            config = null; source = null;
            // File.Exists also returns false for access errors. Only an absent file is missing.
            FileStream file;
            try { file = File.OpenRead(path); }
            catch (FileNotFoundException) { return InputState.Missing; }
            using (file)
            {
                if (file.Length > Json.MaxJsonLength) return InputState.Invalid;
                using (var reader = new BinaryReader(file))
                {
                    int length = (int)file.Length;
                    source = reader.ReadBytes(length);
                    if (source.Length != length) throw new EndOfStreamException();
                }
            }
            try
            {
                string text;
                using (var reader = new StreamReader(new MemoryStream(source), new UTF8Encoding(false, true), true)) text = reader.ReadToEnd();
                var fields = Json.DeserializeObject(text) as IDictionary<string, object>;
                // Constructors supply defaults for legacy optional settings, but must not
                // invent a profile identity or turn an unrelated JSON object into a config.
                object accounts;
                if (!TryField(fields, "Accounts", out accounts) || !(accounts is System.Collections.IList)) return InputState.Invalid;
                foreach (object entry in (System.Collections.IList)accounts)
                {
                    object id;
                    if (!TryField(entry as IDictionary<string, object>, "Id", out id) || !(id is string)) return InputState.Invalid;
                }
                var candidate = Json.ConvertToType<Configuration>(fields);
                Validate(candidate);
                config = candidate;
                return InputState.Valid;
            }
            // Only decoding, conversion and validation errors are content faults.
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (FormatException) { }
            catch (OverflowException) { }
            catch (InvalidCastException) { }
            catch (NotSupportedException) { }
            catch (Exception e)
            {
                // Framework numeric TypeConverters wrap bad input in a plain Exception.
                if (e.GetType() != typeof(Exception) || !(e.InnerException is FormatException || e.InnerException is OverflowException || e.InnerException is ArgumentException)) throw;
            }
            return InputState.Invalid;
        }
        private static bool TryField(IDictionary<string, object> fields, string name, out object value)
        {
            if (fields != null)
                foreach (var pair in fields)
                    if (String.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) { value = pair.Value; return true; }
            value = null; return false;
        }
        private static void Validate(Configuration config)
        {
            if (config == null || config.Version != 1 || config.Accounts == null || config.Accounts.Count > 100) throw new InvalidDataException();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Account a in config.Accounts)
            {
                Guid id;
                if (a == null || a.Id == null || a.Id.Length != 32 || !Guid.TryParseExact(a.Id, "N", out id) || !ids.Add(a.Id)) throw new InvalidDataException();
                a.Name = CleanName(a.Name); a.Zoom = Math.Max(0.5, Math.Min(2, a.Zoom));
                a.RefreshMinutes = Math.Max(1, Math.Min(1440, a.RefreshMinutes));
                if (a.RemoteResolution != -1 && a.RemoteResolution != 0 && a.RemoteResolution != 1280 && a.RemoteResolution != 1920) a.RemoteResolution = 0;
                a.Width = Math.Max(330, Math.Min(4000, a.Width)); a.Height = Math.Max(420, Math.Min(4000, a.Height));
                if (a.StorageMode != "named" && a.StorageMode != "isolated") a.StorageMode = "named";
            }
        }
        internal static string CleanName(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new InvalidDataException("账号名称不能为空。");
            value = value.Trim(); if (value.Length > 40 || value.Any(Char.IsControl)) throw new InvalidDataException("账号名称限 40 个字符，不能含控制字符。");
            return value;
        }
        internal static bool SameModel(string left, string right)
        {
            // JavaScriptSerializer's reflection caches can change property order between
            // calls, including inside Accounts. Array order, unlike object key order, matters.
            return left == right || (left != null && right != null && SameValue(Json.DeserializeObject(left), Json.DeserializeObject(right)));
        }
        private static bool SameValue(object left, object right)
        {
            var fields = left as IDictionary<string, object>;
            if (fields != null)
            {
                var other = right as IDictionary<string, object>;
                if (other == null || fields.Count != other.Count) return false;
                foreach (var field in fields)
                {
                    object value;
                    if (!other.TryGetValue(field.Key, out value) || !SameValue(field.Value, value)) return false;
                }
                return true;
            }
            var items = left as object[];
            if (items != null)
            {
                var other = right as object[];
                if (other == null || items.Length != other.Length) return false;
                for (int i = 0; i < items.Length; i++) if (!SameValue(items[i], other[i])) return false;
                return true;
            }
            return Object.Equals(left, right);
        }
        internal void Save()
        {
            string text = Json.Serialize(Config);
            if (SameModel(text, savedModel)) { savedModel = text; return; } // Opening the already-selected window calls Save too.
            // The primary may have been damaged externally since Load. Never rotate
            // an unvalidated primary into the known backup, even on an explicit save.
            Configuration existing; byte[] source;
            InputState primary = ReadConfig(ConfigFile, out existing, out source);
            CommitConfig(Encoding.UTF8.GetBytes(text), primary, true);
            savedModel = text;
        }
        private void CommitConfig(byte[] data, InputState primary, bool rotate)
        {
            string previous = primary == InputState.Invalid ? ConfigFile + ".damaged-" + Guid.NewGuid().ToString("N") :
                (primary == InputState.Valid && rotate ? ConfigFile + ".bak" : null);
            CommitFile(ConfigFile, data, primary != InputState.Missing, previous);
        }
        internal static void AtomicWrite(string path, byte[] data, bool backup)
        {
            CommitFile(path, data, File.Exists(path), backup ? path + ".bak" : null);
        }
        private static void CommitFile(string path, byte[] data, bool replace, string previous)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".new-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(data, 0, data.Length); f.Flush(true); }
                if (replace) File.Replace(temp, path, previous); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        internal string ProfileName(Account a) { CheckId(a.Id); return "uc_" + a.Id; }
        internal string DataFolder(Account a)
        {
            CheckId(a.Id);
            return a.StorageMode == "isolated" ? Path.Combine(Root, "IsolatedBrowserData", a.Id) : Path.Combine(Root, "BrowserData");
        }
        internal string VaultPath(Account a) { CheckId(a.Id); return Path.Combine(Root, "TokenVault", a.Id + ".dpapi"); }
        private static void CheckId(string id) { Guid g; if (id == null || id.Length != 32 || !Guid.TryParseExact(id, "N", out g)) throw new InvalidDataException(); }
        private static byte[] Entropy(Account a) { CheckId(a.Id); return Encoding.UTF8.GetBytes("UnicomPhoneClient.TokenVault.v1/" + a.Id); }
        internal void SaveToken(Account a, string token)
        {
            if (String.IsNullOrWhiteSpace(token) || token.Length > 32768) throw new InvalidDataException("Token 为空或过长。");
            byte[] plain = Encoding.UTF8.GetBytes(token);
            try { AtomicWrite(VaultPath(a), ProtectedData.Protect(plain, Entropy(a), DataProtectionScope.CurrentUser), false); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }
        internal string LoadToken(Account a)
        {
            byte[] enc;
            using (var stream = new FileStream(VaultPath(a), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long length = stream.Length;
                if (length > 262144) throw new InvalidDataException();
                enc = new byte[(int)length];
                int offset = 0;
                while (offset < enc.Length)
                {
                    int read = stream.Read(enc, offset, enc.Length - offset);
                    if (read == 0) throw new InvalidDataException("Token vault ended unexpectedly.");
                    offset += read;
                }
                if (stream.ReadByte() != -1) throw new InvalidDataException("Token vault exceeded its declared length.");
            }
            byte[] plain = ProtectedData.Unprotect(enc, Entropy(a), DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); } finally { Array.Clear(plain, 0, plain.Length); }
        }
    }
    internal static class WindowLayout
    {
        internal static Size Preset(int width, int height, int chromeHeight, Rectangle work)
        {
            int totalHeight = height + Math.Max(0, chromeHeight);
            return new Size(Math.Max(330, Math.Min(width, work.Width)), Math.Max(420, Math.Min(totalHeight, work.Height)));
        }
        internal static Rectangle Visible(Rectangle requested, Rectangle work)
        {
            int w = Math.Min(Math.Max(330, requested.Width), work.Width), h = Math.Min(Math.Max(420, requested.Height), work.Height);
            return new Rectangle(Math.Max(work.Left, Math.Min(requested.Left, work.Right - w)), Math.Max(work.Top, Math.Min(requested.Top, work.Bottom - h)), w, h);
        }
        internal static Size OrientationWindowViewport(Size calculated, Size current, bool landscape)
        {
            return new Size(Math.Max(1, calculated.Width), landscape ? Math.Max(1, calculated.Height) : Math.Max(calculated.Height, current.Height));
        }
        internal static Size OrientationViewport(Size current, bool landscape, int resolution)
        {
            return OrientationViewport(current, new Size(Int32.MaxValue, Int32.MaxValue), landscape, resolution);
        }
        internal static Size OrientationViewport(Size current, Size maximum, bool landscape, int resolution)
        {
            double ratio = resolution == 1280 ? 720.0 / 1280.0 : 1080.0 / 1920.0;
            if (landscape) ratio = 1.0 / ratio;
            int currentWidth = Math.Max(1, current.Width), currentHeight = Math.Max(1, current.Height);
            if ((currentWidth > currentHeight) != landscape) { int swap = currentWidth; currentWidth = currentHeight; currentHeight = swap; }
            int maxWidth = Math.Max(1, maximum.Width), maxHeight = Math.Max(1, maximum.Height);
            double currentScale = Math.Min(currentWidth / ratio, currentHeight);
            double maxScale = Math.Min(maxWidth / ratio, maxHeight);
            double scale = Math.Min(currentScale, maxScale);
            int height = Math.Max(1, (int)Math.Floor(scale));
            int width = Math.Max(1, (int)Math.Round(height * ratio));
            if (width > maxWidth) { width = maxWidth; height = Math.Max(1, (int)Math.Floor(width / ratio)); }
            if (height > maxHeight) { height = maxHeight; width = Math.Max(1, (int)Math.Round(height * ratio)); }
            return new Size(width, height);
        }
        internal static Rectangle InitialWindowBounds(Rectangle work, Size size, int ordinal)
        {
            int offset = Math.Max(0, Math.Min(ordinal, 5)) * 28;
            Rectangle requested = new Rectangle(work.Left + 40 + offset, work.Top + 40 + offset, size.Width, size.Height);
            return Visible(requested, work);
        }
        internal static List<Rectangle> ArrangeHorizontal(IList<Size> sizes, Point origin)
        {
            var result = new List<Rectangle>();
            int left = origin.X;
            foreach (Size size in sizes)
            {
                int width = Math.Max(1, size.Width), height = Math.Max(1, size.Height);
                result.Add(new Rectangle(left, origin.Y, width, height));
                left += width;
            }
            return result;
        }
        internal static Rectangle VisibleFrame(Rectangle bounds, System.Windows.Forms.Padding insets)
        {
            return new Rectangle(bounds.Left + insets.Left, bounds.Top + insets.Top,
                Math.Max(1, bounds.Width - insets.Horizontal), Math.Max(1, bounds.Height - insets.Vertical));
        }
        internal static Rectangle OuterFrame(Rectangle bounds, System.Windows.Forms.Padding insets)
        {
            return new Rectangle(bounds.Left - insets.Left, bounds.Top - insets.Top,
                bounds.Width + insets.Horizontal, bounds.Height + insets.Vertical);
        }
        internal static bool CanMaximizeWhileArranged(bool arranged) { return !arranged; }
        internal static Rectangle ResizePreservingPosition(Rectangle original, Size size)
        {
            return new Rectangle(original.X, original.Y, Math.Max(1, size.Width), Math.Max(1, size.Height));
        }
        internal static List<Rectangle> TranslateWindows(IList<Rectangle> bounds, int dx, int dy)
        {
            var result = new List<Rectangle>(bounds.Count);
            foreach (Rectangle rect in bounds) result.Add(new Rectangle(rect.X + dx, rect.Y + dy, rect.Width, rect.Height));
            return result;
        }
        internal static List<Rectangle> ReflowAfterResize(IList<Rectangle> bounds, int index, Rectangle resized)
        {
            if (index < 0 || index >= bounds.Count) throw new ArgumentOutOfRangeException("index");
            var result = new List<Rectangle>(bounds);
            int left = index == 0 ? resized.Left : bounds[index - 1].Right;
            int top = index == 0 ? resized.Top : bounds[0].Top;
            resized = new Rectangle(left, top, resized.Width, resized.Height);
            result[index] = resized;
            left = resized.Right;
            for (int i = index + 1; i < result.Count; i++)
            {
                Rectangle current = result[i];
                result[i] = new Rectangle(left, resized.Top, current.Width, current.Height);
                left = result[i].Right;
            }
            return result;
        }
        internal static Rectangle TileBounds(Rectangle cell)
        {
            int width = Math.Min(cell.Width, Math.Max(Math.Min(260, cell.Width), cell.Width - 8));
            int height = Math.Min(cell.Height, Math.Max(Math.Min(300, cell.Height), cell.Height - 8));
            return new Rectangle(cell.Left + (cell.Width - width) / 2, cell.Top + (cell.Height - height) / 2, width, height);
        }
        internal static List<Rectangle> Tile(int count, Rectangle work)
        {
            var result = new List<Rectangle>(); if (count < 1) return result;
            int cols = Math.Max(1, Math.Min(count, (int)Math.Ceiling(Math.Sqrt(count * work.Width / (double)work.Height))));
            int rows = (int)Math.Ceiling(count / (double)cols);
            for (int i = 0; i < count; i++)
            {
                int col = i % cols, row = i / cols;
                int left = work.Left + col * work.Width / cols, right = work.Left + (col + 1) * work.Width / cols;
                int top = work.Top + row * work.Height / rows, bottom = work.Top + (row + 1) * work.Height / rows;
                result.Add(new Rectangle(left, top, right - left, bottom - top));
            }
            return result;
        }
    }
}
