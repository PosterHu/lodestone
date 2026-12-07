param([string]$Core = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.Core.dll"))

# Verifies the device-code login link carries the code, which is the fix for the
# "browser jump opened a page that still asked me to type the code" report.

Add-Type -AssemblyName System.Core

$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Core))
$t = $coreAsm.GetType("Lodestone.Accounts.DeviceCodePrompt")
if (-not $t) { "TYPE_NOT_FOUND"; exit 1 }

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}

function New-Prompt($complete, $uri, $code) {
    $p = [System.Activator]::CreateInstance($t)
    $p.VerificationUriComplete = $complete
    $p.VerificationUri = $uri
    $p.UserCode = $code
    return $p
}

# 1. Microsoft supplies verification_uri_complete: use it verbatim.
$p = New-Prompt "https://microsoft.com/link?otc=ABC123" "https://microsoft.com/link" "ABC123"
$link = $p.BrowserLink()
Check "complete uri used as-is" ($link -eq "https://microsoft.com/link?otc=ABC123") $link

# 2. No complete uri: ?otc= is appended to verification_uri.
$p = New-Prompt "" "https://microsoft.com/link" "K7QP2M9X4B"
$link = $p.BrowserLink()
Check "otc appended" ($link -eq "https://microsoft.com/link?otc=K7QP2M9X4B") $link

# 3. verification_uri already has a query string: use & instead of ?.
$p = New-Prompt "" "https://microsoft.com/link?x=1" "CODE99"
$link = $p.BrowserLink()
Check "ampersand when query exists" ($link -eq "https://microsoft.com/link?x=1&otc=CODE99") $link

# 4. No code: return the bare uri rather than a link with an empty otc.
$p = New-Prompt "" "https://microsoft.com/link" ""
$link = $p.BrowserLink()
Check "bare uri without code" ($link -eq "https://microsoft.com/link") $link

# 5. Nothing at all must not throw.
$p = New-Prompt "" "" ""
$link = $p.BrowserLink()
Check "empty prompt is empty" ($link -eq "") "[$link]"

"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
