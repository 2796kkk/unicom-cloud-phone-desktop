[CmdletBinding()]param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tmp = Join-Path $root ('audit-scratch\clipwin-' + [Guid]::NewGuid().ToString('N').Substring(0,10))
[void][IO.Directory]::CreateDirectory($tmp)
$oldTemp=$env:TEMP; $oldTmp=$env:TMP
try {
    $env:TEMP=$env:TMP=$tmp
    $cs = @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
class PrivateClipboard {
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr station);
    [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attrs);
    [DllImport("user32.dll", SetLastError=true)] static extern bool SetThreadDesktop(IntPtr desk);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool GetUserObjectInformation(IntPtr h,int index,System.Text.StringBuilder name,int cb,out int needed);
    [STAThread] static int Main(){
        string id="ClipVerify"+Guid.NewGuid().ToString("N");
        IntPtr station=CreateWindowStation(id,0,0x000f037f,IntPtr.Zero);
        if(station==IntPtr.Zero||!SetProcessWindowStation(station))return 2;
        IntPtr desktop=CreateDesktop("ClipDesktop",IntPtr.Zero,IntPtr.Zero,0,0x000f01ff,IntPtr.Zero);
        if(desktop==IntPtr.Zero){Console.Error.WriteLine("CreateDesktop: "+Marshal.GetLastWin32Error());return 3;}
        int code=9;var worker=new System.Threading.Thread(delegate(){if(!SetThreadDesktop(desktop)){Console.Error.WriteLine("SetThreadDesktop: "+Marshal.GetLastWin32Error());return;}code=Check(id);});worker.SetApartmentState(System.Threading.ApartmentState.STA);worker.Start();worker.Join();return code;
    }
    static int Check(string id){
        var name=new System.Text.StringBuilder(256);int needed;
        if(!GetUserObjectInformation(GetProcessWindowStation(),2,name,name.Capacity*2,out needed)||!String.Equals(name.ToString(),id,StringComparison.OrdinalIgnoreCase))return 4;
        // Never touch WinSta0, even on failure. Process exit releases private handles.
        string toCloud="PC\u2192Android \u4e2d\u6587\r\nLine two\t\ud83d\udcf1";
        string fromCloud="Android\u2192Windows\r\n\u526a\u8d34\u677f \ud83d\ude03";
        Clipboard.SetText(toCloud,TextDataFormat.UnicodeText);
        if(!String.Equals(Clipboard.GetText(TextDataFormat.UnicodeText),toCloud,StringComparison.Ordinal))return 5;
        Clipboard.SetText(fromCloud,TextDataFormat.UnicodeText);
        if(!String.Equals(Clipboard.GetText(TextDataFormat.UnicodeText),fromCloud,StringComparison.Ordinal))return 6;
        Console.WriteLine("PASS: isolated Windows station, two distinct Unicode clipboard writes and reads; CRLF, tab, surrogate pairs intact. No user clipboard access.");return 0;
    }
}
'@
    $source=Join-Path $tmp 'PrivateClipboard.cs'; $exe=Join-Path $tmp 'PrivateClipboard.exe'
    [IO.File]::WriteAllText($source,$cs)
    $fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    & (Join-Path $fw 'csc.exe') /nologo /target:exe /platform:x64 ('/reference:'+(Join-Path $fw 'System.Windows.Forms.dll')) ('/out:'+$exe) $source
    if ($LASTEXITCODE) { throw 'Compile failed' }
    & $exe; if($LASTEXITCODE){throw "Isolated WinForms clipboard check failed: $LASTEXITCODE"}
}finally{$env:TEMP=$oldTemp;$env:TMP=$oldTmp}
