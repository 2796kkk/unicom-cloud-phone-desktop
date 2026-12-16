# Run with Windows PowerShell. Compiles only the isolated helper and its probe, in memory.
# No app start, WebView, real shell launch, clipboard access or network request.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = [IO.File]::ReadAllText((Join-Path $root 'src\ClipRoomDialog.cs'))
$probe = @'
namespace UnicomPhoneClient
{
    public static class ClipRoomOfflineProbe
    {
        private static void Check(bool pass, string label)
        {
            if (!pass) throw new System.Exception(label);
        }

        public static void Run()
        {
            var a = new ClipRoomSession();
            var b = new ClipRoomSession();
            string a0 = a.Room, b0 = b.Room;
            var pattern = @"\A[0123456789abcdefghjkmnpqrstvwxyz]{10}\z";
            Check(System.Text.RegularExpressions.Regex.IsMatch(a0, pattern) &&
                  System.Text.RegularExpressions.Regex.IsMatch(b0, pattern) && a0 != b0, "random window rooms");
            var launched = new System.Collections.Generic.List<string>();
            string prefix = "https://88.5aos.com/?room=";
            Check(a.Open(a.Room, launched.Add) && a.Open(a.Room, launched.Add) && b.Open(b.Room, launched.Add), "open");
            Check(launched.Count == 3 && launched[0] == prefix + a0 && launched[1] == launched[0] &&
                  launched[2] == prefix + b0, "repeat and independent launch");

            string custom = "A&room=#/%+?\u623f\U0001F600";
            string expected = prefix + "A%26room%3D%23%2F%25%2B%3F%E6%88%BF%F0%9F%98%80";
            Check(a.Open(custom, launched.Add) && a.Open(a.Room, launched.Add) && launched[3] == expected &&
                  launched[4] == expected && a.Room == custom && b.Room == b0, "custom room encoding and isolation");
            foreach (string bad in new string[] { null, "", " ", "x y", "a\r\nb", "a\0b", "x\u202Ey", "\uD800", "\uDC00", new string('z', 65) })
            {
                string url;
                Check(!ClipRoomSession.TryGetUrl(bad, out url) && url == null && !a.Open(bad, launched.Add), "reject invalid input");
            }
            Check(launched.Count == 5 && a.Room == custom && b.Room == b0, "invalid input did not launch or change room");
            string limit;
            Check(ClipRoomSession.TryGetUrl("a", out limit) && ClipRoomSession.TryGetUrl(new string('z', 64), out limit), "length boundaries");
            string cloud;
            Check(ClipRoomSession.TryGetCloudLaunchUrl("ab123", out cloud) && cloud == prefix + "ab123", "safe cloud URL");
            string injection = "https://evil.test/?room=x";
            Check(ClipRoomSession.TryGetCloudLaunchUrl(injection, out cloud) && cloud == prefix + System.Uri.EscapeDataString(injection) && new System.Uri(cloud).Host == "88.5aos.com", "input remains in fixed origin room parameter");
        }
    }
}
'@
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
$scratch = Join-Path $PSScriptRoot ('cliproom-test-' + [Guid]::NewGuid().ToString('N'))
try {
    [void][IO.Directory]::CreateDirectory($scratch)
    $env:TEMP = $scratch
    $env:TMP = $scratch
    Add-Type -TypeDefinition ($source + "`n" + $probe) -ReferencedAssemblies 'System.dll','System.Drawing.dll','System.Windows.Forms.dll'
    [UnicomPhoneClient.ClipRoomOfflineProbe]::Run()
    'PASS: ClipRoom URL encoding, input constraints, repeat opens and window isolation (offline).'
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch -Recurse -Force }
}
