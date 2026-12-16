# Windows PowerShell 5.1. Default: exercise the built client's embedded adapter.
# -SourceAdapter explicitly tests the working JS instead; never silently fall back.
# Scope: genuine WebView2 DOM, document-start adapter, message delivery and a .NET
# host pulling into memory. Vue, SDK, media readiness and document focus are fixtures.
# Not MainWindow foreground/epoch/RPC, OS clipboard, keyboard, live site or device.
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(ParameterSetName='Build')][string]$ClientExe,
    [Parameter(Mandatory=$true,ParameterSetName='Source')][switch]$SourceAdapter
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if ([IO.Path]::GetPathRoot($project) -ne 'E:\') { throw 'An E: project directory is required.' }
if ($SourceAdapter) { $inputFile = Get-Item -LiteralPath (Join-Path $project 'src\site-adapter.js'); $mode = 'source' }
else {
    if (!$ClientExe) { $ClientExe = Join-Path $project 'audit-scratch\clipboard-candidate-01\UnicomPhoneClient.exe' }
    $inputFile = Get-Item -LiteralPath $ClientExe; $mode = 'embedded'
}
$run = Join-Path $PSScriptRoot ('clip-wv-' + [guid]::NewGuid().ToString('N').Substring(0,12))
New-Item -ItemType Directory -Path $run | Out-Null
$oldTemp = $env:TEMP; $oldTmp = $env:TMP
try {
    $env:TMP = $run; $env:TEMP = $run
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
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class ClipboardProbe {
    const string Doc = "https://uphone.wo-adv.cn/cloudphone/", Page = Doc + "#/phone";
    const string Html = @"<!doctype html><meta charset=utf-8>
<script type='application/x-fixture' src='/cloudphone/static/js/app.16ba2879d65ceb72d3c9.js'></script>
<div id='app'><div class='page'><div id='video-wrap' class='video-wrap'><video id='video' class='phone-video' data-v-video123></video></div><div class='stats-performance'></div></div></div>
<script>
'use strict';
const app=document.querySelector('#app'), shell=app.firstElementChild, wrap=shell.firstElementChild, video=wrap.firstElementChild;
let focused=true, handlers=new Map(), sent=[], oldHandler;
Object.defineProperty(document,'hasFocus',{value:()=>focused});
Object.defineProperty(document,'visibilityState',{get:()=>'visible'});
Object.defineProperty(video,'readyState',{get:()=>3});
const sdk={open:true,disconnected:false,sendClipboardText(t){sent.push(t)},on(k,f){handlers.set(k,f)},off(k,f){if(handlers.get(k)===f)handlers.delete(k)}};
const stats={el:shell.lastElementChild,type:{name:'Performance'},props:{'cloud-phone':sdk}};
const component={type:{name:'CloudPhone'},isMounted:true,isUnmounted:false,subTree:{children:[{el:shell,children:[null,null,{el:wrap},stats]}]}};
const record={path:'/phone',name:'phone',instances:{default:{$:component}}};
app.__vue_app__={_container:app,config:{globalProperties:{$router:{currentRoute:{value:{path:'/phone',name:'phone',matched:[record]}}}}}};
function emit(t){const h=handlers.get('ClipboardMessage');if(h)h(t)}
</script>";
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static string stage="startup";
    static int notices, fences, bad;
    static void Need(bool ok) { if(!ok) throw new InvalidOperationException(); }
    // Fence is sent by the same top-level document after all earlier postMessage calls.
    // Never print a raw message, script result, fixture text or exception message.
    static void Message(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
        try {
            var msg=Json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson);
            string type=(string)msg["type"];
            if(e.Source!=Page || msg.Count!=1) bad++;
            else if(type=="uc-clipboard-ready") notices++;
            else if(type=="probe-fence") fences++;
            else bad++;
        } catch { bad++; }
    }
    static async Task Fence(CoreWebView2 c, int expected) {
        int next=fences+1;
        await c.ExecuteScriptAsync("chrome.webview.postMessage({type:'probe-fence'})");
        for(int i=0; i<150 && fences<next; i++) await Task.Delay(20);
        Need(fences==next && notices==expected && bad==0);
    }
    static async Task Check(CoreWebView2 c,string expression) {
        Need(await c.ExecuteScriptAsync("(function(){return !!("+expression+")})()") == "true");
    }
    static async Task Empty(CoreWebView2 c) {
        await Check(c,"(()=>{let r=__ucClient.takeClipboardText();return r.ok===false && r.text==='';})()");
    }
    static async Task Arm(CoreWebView2 c) {
        await Check(c,"(()=>{let r=__ucClient.setClipboardActive(true);return r.ok && r.active && r.pasteText && r.takeClipboardText;})()");
    }
    static async Task Test(string input,string mode) {
        string adapter;
        if(mode=="embedded") {
            // Read the manifest resource, not an adjacent loose JS. No client entry point.
            using(var stream=Assembly.ReflectionOnlyLoadFrom(input).GetManifestResourceStream("UnicomPhoneClient.site-adapter.js"))
            using(var reader=new StreamReader(stream)) adapter=reader.ReadToEnd();
        } else adapter=File.ReadAllText(input,Encoding.UTF8);
        string dir=AppDomain.CurrentDomain.BaseDirectory, profile=Path.Combine(dir,"ud");
        using(var form=new Form()) using(var web=new WebView2()) {
            form.Controls.Add(web); var handle=form.Handle; handle=web.Handle;
            var opts=new CoreWebView2EnvironmentOptions();
            opts.AdditionalBrowserArguments="--disable-background-networking --disable-component-update --disable-sync --disable-quic --disable-breakpad --no-pings --proxy-server=http://127.0.0.1:0 --proxy-bypass-list=<-loopback> --host-resolver-rules=\"MAP * ~NOTFOUND\"";
            var env=await CoreWebView2Environment.CreateAsync(null,profile,opts);
            Need(String.Equals(Path.GetFullPath(env.UserDataFolder),profile,StringComparison.OrdinalIgnoreCase));
            await web.EnsureCoreWebView2Async(env); var c=web.CoreWebView2;
            c.Settings.AreHostObjectsAllowed=false; c.Settings.AreDevToolsEnabled=false;
            c.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            c.NewWindowRequested+=(s,e)=>e.Handled=true; c.DownloadStarting+=(s,e)=>e.Cancel=true;
            c.NavigationStarting+=(s,e)=>{if(e.Uri!=Page)e.Cancel=true;};
            c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            int docs=0;
            c.WebResourceRequested+=(s,e)=>{
                e.Response=env.CreateWebResourceResponse(null,403,"Blocked","Cache-Control: no-store");
                if((e.Request.Uri==Doc || e.Request.Uri==Page) && e.Request.Method=="GET" && e.ResourceContext==CoreWebView2WebResourceContext.Document) {
                    docs++; e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Html)),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
                }
            };
            c.WebMessageReceived+=Message;
            await c.AddScriptToExecuteOnDocumentCreatedAsync(adapter);
            stage="local document";
            var nav=new TaskCompletionSource<bool>(); c.NavigationCompleted+=(s,e)=>nav.TrySetResult(e.IsSuccess);
            c.Navigate(Page); Need(await nav.Task && docs==1);
            // Independent, synthetic outbound/inbound strings. Compare code units incl.
            // CRLF, LF, trailing space, astral character and non-normalized combining mark.
            string outText="out-\u4e2d\r\n\ud83d\ude80\ne\u0301 ", inText="in-\u6587\n\ud83c\udf08\r\na\u0308 ";
            string o=Json.Serialize(outText), i=Json.Serialize(inText);
            stage="fixture bootstrap"; await Check(c,"typeof emit==='function' && sent.length===0");
            stage="adapter bootstrap"; await Check(c,"typeof window.__ucClient==='object' && typeof __ucClient.pasteText==='function'");
            stage="default inbound opt-out"; await Check(c,"!handlers.has('ClipboardMessage')");
            stage="opt-out notification"; await c.ExecuteScriptAsync("emit("+i+")"); await Fence(c,0);
            stage="opt-out take"; await Empty(c);
            stage="explicit host-to-SDK delivery independent of inbound opt-in";
            await Check(c,"__ucClient.pasteText("+o+").sent===true && sent.length===1 && sent[0]==="+o);
            stage="inbound opt-in"; await Arm(c);
            stage="body-free ready then one exact host pull";
            await c.ExecuteScriptAsync("emit("+i+")"); await Fence(c,1);
            var value=Json.Deserialize<Dictionary<string,object>>(await c.ExecuteScriptAsync("__ucClient.takeClipboardText()"));
            Need((bool)value["ok"] && String.Equals((string)value["text"],inText,StringComparison.Ordinal)); value.Clear();
            await Empty(c);
            stage="stale ready after focus loss";
            await c.ExecuteScriptAsync("emit('pending-focus');oldHandler=handlers.get('ClipboardMessage')"); await Fence(c,2);
            // No blur event here: the adapter must re-check focus when the host pulls.
            await c.ExecuteScriptAsync("focused=false"); await Empty(c);
            await Check(c,"!__ucClient.setClipboardActive(true).ok && !__ucClient.pasteText("+o+").ok && sent.length===1");
            await c.ExecuteScriptAsync("focused=true"); await Arm(c); await c.ExecuteScriptAsync("oldHandler('late-focus')");
            await Fence(c,2); await Empty(c);
            stage="stale ready after opt-out / old callback after re-arm";
            await c.ExecuteScriptAsync("emit('pending-disable');oldHandler=handlers.get('ClipboardMessage')"); await Fence(c,3);
            await Check(c,"__ucClient.setClipboardActive(false).ok && !handlers.has('ClipboardMessage')"); await Empty(c);
            await c.ExecuteScriptAsync("emit('disabled')"); await Fence(c,3); await Empty(c);
            await Arm(c); await c.ExecuteScriptAsync("oldHandler('late-disable')"); await Fence(c,3); await Empty(c);
            Console.WriteLine("PASS ({0}, WebView2 {1}): both directions exact; metadata-only notices; opt-out, focus loss and stale callbacks rejected.", mode, env.BrowserVersionString);
        }
    }
    [STAThread] static int Main(string[] args) {
        foreach(string k in Environment.GetEnvironmentVariables().Keys) if(k.StartsWith("WEBVIEW2_",StringComparison.OrdinalIgnoreCase))Environment.SetEnvironmentVariable(k,null);
        Application.EnableVisualStyles(); int result=1; EventHandler start=null;
        start=async (s,e)=>{Application.Idle-=start; try {await Test(args[0],args[1]);result=0;} catch(Exception ex){Console.Error.WriteLine("FAIL at {0} ({1})",stage,ex.GetType().Name);} finally { Application.ExitThread(); }};
        Application.Idle+=start; Application.Run(); return result;
    }
}
'@
    $cs = Join-Path $run 'Probe.cs'; [IO.File]::WriteAllText($cs,$code)
    $exe = Join-Path $run 'Probe.exe'; $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $argsCsc = @('/nologo','/noconfig','/codepage:65001','/platform:x64','/target:exe',"/out:$exe")
    foreach ($dll in 'System','System.Core','System.Drawing','System.Windows.Forms','System.Web.Extensions') { $argsCsc += '/r:' + (Join-Path $fw "$dll.dll") }
    foreach ($dll in 'Core','WinForms') { $argsCsc += '/r:' + (Join-Path $run "Microsoft.Web.WebView2.$dll.dll") }
    & (Join-Path $fw 'csc.exe') @argsCsc $cs
    if ($LASTEXITCODE -ne 0) { throw 'Probe compilation failed.' }
    $si = New-Object Diagnostics.ProcessStartInfo
    $si.FileName = $exe; $si.WorkingDirectory = $run; $si.UseShellExecute = $false
    $si.Arguments = '"' + $inputFile.FullName + '" ' + $mode
    $p = [Diagnostics.Process]::Start($si)
    try {
        if (!$p.WaitForExit(60000)) { $p.Kill(); $p.WaitForExit(); throw 'Owned probe timed out.' }
        if ($p.ExitCode -ne 0) { throw 'Clipboard WebView probe failed.' }
    } finally { $p.Dispose() }
} finally {
    $env:TEMP = $oldTemp; $env:TMP = $oldTmp
    for ($n=0; $n -lt 20; $n++) {
        try { Remove-Item -LiteralPath $run -Recurse -Force -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 200 }
    }
    if (Test-Path -LiteralPath $run) { Write-Warning "Synthetic run files remain at $run" }
}
