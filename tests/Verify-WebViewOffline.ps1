# Windows PowerShell 5.1. No restore, build.ps1, client entry point or desktop input.
# Scope: real MainWindow.SetOrientation / ReloadPage and document-start adapter;
# bypass normal browser initialization, permissions UI and live-page RPC (offlineUi).
# Each invocation owns a new short directory under tests. No profile is reused.
[CmdletBinding()]param()
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if ([IO.Path]::GetPathRoot($project) -ne 'E:\') { throw 'An E: project directory is required.' }
$run = Join-Path $PSScriptRoot ('wv-' + [guid]::NewGuid().ToString('N').Substring(0,10))
New-Item -ItemType Directory -Path $run | Out-Null
$oldTemp = $env:TEMP; $oldTmp = $env:TMP
try {
    $env:TMP = $run; $env:TEMP = $run
    $src = Join-Path $project 'src'
    $zip = Join-Path $project 'packages\webview2-1.0.2592.51\package.zip'
    if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne '805C79E05184FAB18C9FE7B8BA820C598399B97ADC1FBF5B0EA490EFAD91D5B8') { throw 'Local SDK checksum mismatch.' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($entry in 'lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','runtimes/win-x64/native/WebView2Loader.dll') {
            $item = $archive.GetEntry($entry)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($item,(Join-Path $run $item.Name))
        }
    } finally { $archive.Dispose() }
    $code = @'
using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using UnicomPhoneClient;

internal static class OfflineProbe {
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Page = "https://uphone.wo-adv.cn/offline-probe";
    static FieldInfo Field(string name) { return typeof(MainWindow).GetField(name, Private); }
    static object Call(MainWindow w, string method, params object[] args) { return typeof(MainWindow).GetMethod(method, Private).Invoke(w, args); }
    static async Task Navigate(CoreWebView2 c, Action start) {
        var done = new TaskCompletionSource<bool>();
        EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (s,e) => done.TrySetResult(e.IsSuccess);
        c.NavigationCompleted += handler;
        try { start(); if (!await done.Task) throw new Exception("Synthetic navigation failed"); }
        finally { c.NavigationCompleted -= handler; }
    }
    static async Task Check(CoreWebView2 c, string expected) {
        string actual = await c.ExecuteScriptAsync("window.firstRead");
        if (actual != "\"" + expected + "\"") throw new Exception("Expected " + expected + ", observed " + actual);
        Console.WriteLine("Document first script: " + expected);
    }
    static async Task Test(string dir) {
        // No default root lookup, Storage.Load, client Program.Main, or Shown event.
        var account = new Account { Name = "Synthetic" };
        var store = new Storage(Path.Combine(dir,"store")) { Config = new Configuration() };
        store.Config.Accounts.Add(account); store.Config.SelectedId = account.Id;
        using (var context = new ClientContext(store,"",true))
        using (var window = new MainWindow(context, account, true)) {
            var web = (WebView2)Field("web").GetValue(window);
            var hwnd = window.Handle; hwnd = web.Handle;
            string profile = Path.Combine(dir,"ud");
            var options = new CoreWebView2EnvironmentOptions();
            options.AdditionalBrowserArguments = "--disable-background-networking --disable-component-update --disable-sync --disable-quic --disable-breakpad --no-pings --proxy-server=http://127.0.0.1:0 --proxy-bypass-list=<-loopback> --host-resolver-rules=\"MAP * ~NOTFOUND\"";
            var env = await CoreWebView2Environment.CreateAsync(null, profile, options);
            if (!String.Equals(Path.GetFullPath(env.UserDataFolder),profile,StringComparison.OrdinalIgnoreCase)) throw new Exception("Unexpected user data folder");
            await web.EnsureCoreWebView2Async(env);
            var c = web.CoreWebView2; int docs = 0;
            Console.WriteLine("WebView2 " + env.BrowserVersionString + " (Framework x64 / STA)");
            c.Settings.AreHostObjectsAllowed = false;
            c.PermissionRequested += (s,e) => e.State = CoreWebView2PermissionState.Deny;
            c.NewWindowRequested += (s,e) => e.Handled = true;
            c.DownloadStarting += (s,e) => e.Cancel = true;
            c.NavigationStarting += (s,e) => { if (e.Uri != Page) e.Cancel = true; };
            c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            c.WebResourceRequested += (s,e) => {
                // Never pass a request through, including favicons and unexpected resources.
                e.Response = env.CreateWebResourceResponse(null,403,"Blocked","Cache-Control: no-store");
                if (e.Request.Uri != Page || e.Request.Method != "GET" || e.ResourceContext != CoreWebView2WebResourceContext.Document) return;
                string html = "<!doctype html><script>window.firstRead=['" + (++docs) + "',window.__ucClientOrientationDefault,screen.orientation.type,screen.orientation.angle].join('|')</script>";
                e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; connect-src 'none'");
            };
            string id = await c.AddScriptToExecuteOnDocumentCreatedAsync(MainWindow.LoadAdapter(account.Landscape));
            Field("orientationScriptId").SetValue(window,id); Field("ready").SetValue(window,true);
            ((ToolStripMenuItem)Field("orientationMenu").GetValue(window)).Enabled = true;
            await Navigate(c, () => c.Navigate(Page));
            await Check(c,"1|portrait|portrait-primary|0");
            await (Task)Call(window,"SetOrientation",true);
            if (!account.Landscape) throw new Exception("MainWindow did not accept landscape");
            await Navigate(c, () => Call(window,"ReloadPage"));
            await Check(c,"2|landscape|landscape-primary|90");
        }
    }
    [STAThread] static int Main() {
        // Prevent inherited WebView2 overrides (including developer/debug settings).
        foreach (string key in Environment.GetEnvironmentVariables().Keys)
            if (key.StartsWith("WEBVIEW2_",StringComparison.OrdinalIgnoreCase)) Environment.SetEnvironmentVariable(key,null);
        Application.EnableVisualStyles(); int result = 1;
        EventHandler start = null;
        start = async (s,e) => { Application.Idle -= start;
            try { await Test(AppDomain.CurrentDomain.BaseDirectory); result = 0; }
            catch(Exception ex) { Console.Error.WriteLine(ex); }
            finally { Application.ExitThread(); }
        };
        Application.Idle += start; Application.Run(); return result;
    }
}
'@
    $cs = Join-Path $run 'Probe.cs'; [IO.File]::WriteAllText($cs,$code)
    $exe = Join-Path $run 'Probe.exe'
    $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $argsCsc = @('/nologo','/noconfig','/codepage:65001','/platform:x64','/target:exe','/main:OfflineProbe',"/out:$exe")
    foreach ($dll in 'System','System.Core','System.Xml','System.Security','System.Drawing','System.Windows.Forms','System.Web.Extensions') { $argsCsc += '/r:' + (Join-Path $fw "$dll.dll") }
    foreach ($dll in 'Core','WinForms') { $argsCsc += '/r:' + (Join-Path $run "Microsoft.Web.WebView2.$dll.dll") }
    $argsCsc += '/resource:' + (Join-Path $src 'site-adapter.js') + ',UnicomPhoneClient.site-adapter.js'
    $argsCsc += @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -File | ForEach-Object FullName); $argsCsc += $cs
    & (Join-Path $fw 'csc.exe') @argsCsc
    if ($LASTEXITCODE -ne 0) { throw 'Offline probe compilation failed.' }
    $si = New-Object Diagnostics.ProcessStartInfo
    $si.FileName = $exe; $si.WorkingDirectory = $run; $si.UseShellExecute = $false
    $p = [Diagnostics.Process]::Start($si)
    try {
        if (!$p.WaitForExit(45000)) { $p.Kill(); $p.WaitForExit(); throw 'Offline probe timed out.' }
        if ($p.ExitCode -ne 0) { throw "Offline probe failed ($($p.ExitCode))." }
    } finally { $p.Dispose() }
    Write-Output 'PASS: real MainWindow orientation switch -> reload -> new document starts in landscape.'
} finally {
    $env:TEMP = $oldTemp; $env:TMP = $oldTmp
    # WebView2 subprocesses can briefly retain locks after the owning control closes.
    for ($n=0; $n -lt 15; $n++) {
        try { Remove-Item -LiteralPath $run -Recurse -Force -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 200 }
    }
    if (Test-Path -LiteralPath $run) { Write-Warning "Synthetic run files remain at $run" }
}
