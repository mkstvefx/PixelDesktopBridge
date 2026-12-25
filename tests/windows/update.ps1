# Lets the installed application update itself, with the program exactly as it is delivered. Because the next version does not exist
# yet, this computer plays GitHub for a while: it answers for github.com with a certificate that only it trusts, and offers the
# installer that was just built under a higher number. For machines that are thrown away afterwards.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Screen.ps1"
. "$PSScriptRoot/App.ps1"
Set-ScreenSize 1920 1080
if ($env:CI -ne 'true') { throw 'This changes the hosts file and the trusted certificates. It is meant for CI only.' }

$folder = Install-App
$program = "$folder\PixelDesktopBridge.exe"
$installed = (Get-Item "$folder\unins000.dat").LastWriteTime

# The release that does not exist.
$setup = Get-ChildItem artifacts/release/*-setup.exe | Select-Object -First 1
$name = 'PixelDesktopBridge-99.0.0-x64-setup.exe'
$site = New-Item -ItemType Directory -Force "$env:TEMP\site"
$releases = "$site\mkstvefx\PixelDesktopBridge\releases"
[void](New-Item -ItemType Directory -Force "$releases\latest\download", "$releases\download\v99.0.0")
Copy-Item $setup.FullName "$releases\download\v99.0.0\$name"
$sum = (Get-FileHash $setup.FullName).Hash.ToLowerInvariant()
$list = "$releases\latest\download\SHA256SUMS.txt"

# GitHub.
$openssl = "$env:ProgramFiles\Git\usr\bin\openssl.exe"
& $openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=github.com' -addext 'subjectAltName=DNS:github.com' -keyout "$env:TEMP\key.pem" -out "$env:TEMP\cert.pem" 2>$null
$certificate = Import-Certificate "$env:TEMP\cert.pem" -CertStoreLocation Cert:\LocalMachine\Root
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$before = Get-Content $hosts -Raw
@'
import functools, http.server, ssl, sys
handler = functools.partial(http.server.SimpleHTTPRequestHandler, directory=sys.argv[1])
server = http.server.ThreadingHTTPServer(("127.0.0.1", 443), handler)
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain(sys.argv[2], sys.argv[3])
server.socket = context.wrap_socket(server.socket, server_side=True)
server.serve_forever()
'@ | Set-Content "$env:TEMP\github.py"
$github = Start-Process python "$env:TEMP\github.py", $site, "$env:TEMP\cert.pem", "$env:TEMP\key.pem" -PassThru -NoNewWindow -RedirectStandardError requests.txt

try {
    Add-Content $hosts "`r`n127.0.0.1 github.com"
    Clear-DnsClientCache
    # The application asks once when it starts, so the answer has to be ready.
    foreach ($attempt in 1..120) {
        if (Get-NetTCPConnection -State Listen -LocalPort 443 -ErrorAction SilentlyContinue) { break }
        if ($github.HasExited -or $attempt -eq 120) { throw "the stand-in for GitHub did not start: $(Get-Content requests.txt)" }
        Start-Sleep -Milliseconds 500
    }

    # A file that is not the published one is not installed.
    "$('0' * 64)  $name" | Set-Content $list
    $app = Start-Process $program -PassThru
    [void](Wait-Element UpdateNow -Seconds 60)
    Start-Sleep 1
    Save-Screen update-offer
    Invoke-Element UpdateNow
    Wait-AnyText 'not the one that was published'
    Save-Screen update-refused
    if ($app.HasExited) { throw 'the application has closed for a file that is not the published one' }

    "$sum  $name" | Set-Content $list
    Invoke-Element UpdateLater
    Start-Sleep 1
    if (Find-Element UpdateNow) { throw '"Later" did not take the offer away' }
    Invoke-Element Settings
    Invoke-Element CheckForUpdate
    [void](Wait-Element UpdateNow)
    $begin = Get-Date
    Invoke-Element UpdateNow
    if (-not $app.WaitForExit(5000)) { Save-Screen update-start }
    if (-not $app.WaitForExit(60000)) { Save-Screen update-stuck; throw 'the application does not close for the update' }
    "closed after $([int]((Get-Date) - $begin).TotalSeconds) s"
    foreach ($attempt in 1..240) {
        Start-Sleep -Milliseconds 500
        if ($attempt -eq 1) { Save-Screen update-setup }
        $new = Get-Process PixelDesktopBridge -ErrorAction SilentlyContinue
        if ($new) { break }
    }
    if (-not $new) { Save-Screen update-stuck; throw 'the application did not open again after the update' }
    "open again after $([int]((Get-Date) - $begin).TotalSeconds) s"
    [void](Wait-Element UpdateNow -Seconds 60)
    Save-Screen update-done
    if ((Get-Item "$folder\unins000.dat").LastWriteTime -le $installed) { throw 'nothing was installed' }
    if ((Get-Process PixelDesktopBridge).Path -ne $program) { throw 'another copy was installed' }
    if (Get-Process *-setup* -ErrorAction SilentlyContinue) { throw 'setup is still running' }
    'the application has updated itself'
}
finally {
    Show-AppLog
    Get-Content requests.txt
    Set-Content $hosts $before
    Stop-Process -Id $github.Id
    Remove-Item "Cert:\LocalMachine\Root\$($certificate.Thumbprint)"
}
