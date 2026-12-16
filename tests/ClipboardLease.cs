// One-shot manual endpoint-test helper. Stores only the pre-test Windows clipboard
// bytes in this process's memory; supports plain text formats only and refuses to
// overwrite any unsupported format. Nothing is written to disk by this helper.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class ClipboardLease
{
    private const uint GMEM_MOVEABLE = 0x0002, GMEM_ZEROINIT = 0x0040;
    private const uint CF_TEXT = 1, CF_OEMTEXT = 7, CF_UNICODETEXT = 13, CF_LOCALE = 16;
    private static readonly Dictionary<uint, byte[]> Saved = new Dictionary<uint, byte[]>();
    private static bool restored;
    private static string sample;

    [DllImport("user32.dll", SetLastError=true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError=true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError=true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError=true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError=true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll", SetLastError=true)] private static extern uint EnumClipboardFormats(uint previous);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern IntPtr GlobalFree(IntPtr memory);

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1) return 2;
        try
        {
            Capture();
            while (!restored)
            {
                using (var pipe = new NamedPipeServerStream(args[0], PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                {
                    pipe.WaitForConnection();
                    using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, true))
                    using (var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true })
                    {
                        string command;
                        while (!restored && (command = reader.ReadLine()) != null)
                        {
                            if (command == "STATUS") writer.WriteLine("READY formats=" + Saved.Count + " bytes=" + TotalBytes());
                            else if (command.StartsWith("SET|", StringComparison.Ordinal))
                            {
                                string value;
                                try { value = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(command.Substring(4))); }
                                catch { writer.WriteLine("BAD_REQUEST"); continue; }
                                if (!Valid(value)) { writer.WriteLine("BAD_REQUEST"); continue; }
                                sample = value;
                                writer.WriteLine(SetText(value) ? "SET_OK" : "SET_FAIL");
                            }
                            else if (command == "CHECK") writer.WriteLine(IsSamplePresent() ? "SAMPLE_PRESENT" : "SAMPLE_NOT_PRESENT");
                            else if (command == "RESTORE")
                            {
                                if (Restore()) { writer.WriteLine("RESTORE_OK"); restored = true; }
                                else writer.WriteLine("RESTORE_FAILED_RETRY_AVAILABLE");
                            }
                            else writer.WriteLine("UNKNOWN_COMMAND");
                        }
                    }
                }
            }
            return 0;
        }
        catch (NotSupportedException) { return 10; }
        catch (ExternalException) { return 11; }
        catch { return 12; }
    }

    private static void Capture()
    {
        RetryOpen();
        try
        {
            uint fmt = 0; long total = 0;
            while ((fmt = EnumClipboardFormats(fmt)) != 0)
            {
                if (fmt != CF_TEXT && fmt != CF_OEMTEXT && fmt != CF_UNICODETEXT && fmt != CF_LOCALE)
                    throw new NotSupportedException();
                IntPtr handle = GetClipboardData(fmt);
                if (handle == IntPtr.Zero) throw new ExternalException();
                ulong size = GlobalSize(handle).ToUInt64();
                if (size == 0 || size > 4 * 1024 * 1024 || total + (long)size > 8 * 1024 * 1024) throw new NotSupportedException();
                IntPtr pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) throw new ExternalException();
                try { var bytes = new byte[(int)size]; Marshal.Copy(pointer, bytes, 0, bytes.Length); Saved.Add(fmt, bytes); total += bytes.Length; }
                finally { GlobalUnlock(handle); }
            }
        }
        finally { CloseClipboard(); }
    }

    private static void RetryOpen()
    {
        for (int i = 0; i < 12; i++) { if (OpenClipboard(IntPtr.Zero)) return; System.Threading.Thread.Sleep(40); }
        throw new ExternalException();
    }

    private static bool SetText(string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
        RetryOpen();
        try
        {
            if (!EmptyClipboard()) return false;
            IntPtr memory = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)bytes.Length);
            if (memory == IntPtr.Zero) return false;
            IntPtr pointer = GlobalLock(memory);
            if (pointer == IntPtr.Zero) { GlobalFree(memory); return false; }
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); } finally { GlobalUnlock(memory); }
            if (SetClipboardData(CF_UNICODETEXT, memory) != IntPtr.Zero) return true;
            GlobalFree(memory); return false;
        }
        finally { CloseClipboard(); }
    }

    private static bool IsSamplePresent()
    {
        if (sample == null) return false;
        RetryOpen();
        try
        {
            IntPtr memory = GetClipboardData(CF_UNICODETEXT);
            if (memory == IntPtr.Zero) return false;
            IntPtr pointer = GlobalLock(memory); if (pointer == IntPtr.Zero) return false;
            try
            {
                ulong size = GlobalSize(memory).ToUInt64();
                if (size == 0 || size > 128 * 1024) return false;
                var bytes = new byte[(int)size]; Marshal.Copy(pointer, bytes, 0, bytes.Length);
                int length = Array.IndexOf<byte>(bytes, 0); if (length < 0) return false; length -= length % 2;
                return String.Equals(Encoding.Unicode.GetString(bytes, 0, length), sample, StringComparison.Ordinal);
            }
            finally { GlobalUnlock(memory); }
        }
        finally { CloseClipboard(); }
    }

    private static bool Restore()
    {
        RetryOpen();
        try
        {
            if (!EmptyClipboard()) return false;
            foreach (var item in Saved)
            {
                IntPtr memory = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)item.Value.Length);
                if (memory == IntPtr.Zero) return false;
                IntPtr pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero) { GlobalFree(memory); return false; }
                try { Marshal.Copy(item.Value, 0, pointer, item.Value.Length); } finally { GlobalUnlock(memory); }
                if (SetClipboardData(item.Key, memory) == IntPtr.Zero) { GlobalFree(memory); return false; }
            }
            return true;
        }
        finally { CloseClipboard(); }
    }

    private static long TotalBytes() { long total = 0; foreach (var item in Saved) total += item.Value.Length; return total; }
    private static bool Valid(string text)
    {
        if (String.IsNullOrEmpty(text) || text.Length > 32768 || text.IndexOf('\0') >= 0) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (Char.IsHighSurrogate(c)) { if (++i >= text.Length || !Char.IsLowSurrogate(text[i])) return false; }
            else if (Char.IsLowSurrogate(c)) return false;
        }
        return true;
    }
}
