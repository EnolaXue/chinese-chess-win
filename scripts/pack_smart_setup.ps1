param(
    [Parameter(Mandatory = $true)]
    [string]$InnerSetupPath,

    [Parameter(Mandatory = $true)]
    [string]$NupkgPath,

    [Parameter(Mandatory = $true)]
    [string]$OutputExePath,

    [Parameter(Mandatory = $false)]
    [string]$IconPath = "src/ChineseChess.App/Assets/app.ico"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $InnerSetupPath)) {
    throw "Inner Velopack setup not found: $InnerSetupPath"
}
if (-not (Test-Path $NupkgPath)) {
    throw "Velopack nupkg not found: $NupkgPath"
}

$cscCandidates = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "Cannot locate .NET Framework csc.exe"
}

$outDir = Split-Path -Parent $OutputExePath
if (-not [string]::IsNullOrWhiteSpace($outDir)) {
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
}

$tempStub = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "cc_smart_stub_$([Guid]::NewGuid().ToString('N')).exe")
$source = Join-Path $PSScriptRoot "SmartInstaller\Program.cs"

# Helper: find exact byte offset of nupkg embedded inside Velopack Setup.exe (avoids duplicating 73MB!)
function Find-EmbeddedOffset {
    param([byte[]]$Haystack, [byte[]]$Needle)
    $hLen = $Haystack.Length
    $nLen = $Needle.Length
    if ($nLen -le 0 -or $nLen -gt $hLen) { return -1 }

    $b0 = $Needle[0]; $b1 = $Needle[1]; $b2 = $Needle[2]; $b3 = $Needle[3]
    $sigLen = [Math]::Min(64, $nLen)
    $limit = $hLen - $nLen
    for ($i = 0; $i -le $limit; $i++) {
        if ($Haystack[$i] -eq $b0 -and $Haystack[$i + 1] -eq $b1 -and $Haystack[$i + 2] -eq $b2 -and $Haystack[$i + 3] -eq $b3) {
            $match = $true
            for ($j = 4; $j -lt $sigLen; $j++) {
                if ($Haystack[$i + $j] -ne $Needle[$j]) { $match = $false; break }
            }
            if ($match) {
                # Full verification at end + middle before accepting
                $mid = [int]($nLen / 2)
                if ($Haystack[$i + $mid] -eq $Needle[$mid] -and $Haystack[$i + $nLen - 1] -eq $Needle[$nLen - 1]) {
                    return $i
                }
            }
        }
    }
    return -1
}

try {
    $args = @(
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/optimize+",
        "/langversion:5",
        "/out:$tempStub",
        "/r:System.Windows.Forms.dll",
        "/r:System.Drawing.dll"
    )
    if (Test-Path $IconPath) {
        $args += "/win32icon:$IconPath"
    }
    $args += $source

    & $csc @args
    if ($LASTEXITCODE -ne 0) {
        throw "csc.exe failed with exit code $LASTEXITCODE"
    }

    $stubBytes = [System.IO.File]::ReadAllBytes($tempStub)
    $setupBytes = [System.IO.File]::ReadAllBytes($InnerSetupPath)
    $nupkgBytes = [System.IO.File]::ReadAllBytes($NupkgPath)

    [long]$setupOffset = $stubBytes.Length
    [long]$setupLength = $setupBytes.Length
    [long]$nupkgOffset = -1
    [long]$nupkgLength = $nupkgBytes.Length

    $embeddedRelOffset = Find-EmbeddedOffset -Haystack $setupBytes -Needle $nupkgBytes
    if ($embeddedRelOffset -ge 0) {
        $nupkgOffset = $setupOffset + $embeddedRelOffset
        Write-Host "Reusing embedded nupkg inside Setup.exe at relative offset $embeddedRelOffset (no size duplication!)"
    } else {
        Write-Host "Embedded nupkg not found verbatim inside Setup.exe; appending nupkg separately."
    }

    # Combine: [stub] + [Setup.exe] + (optional [nupkg]) + [40B footer]
    $outStream = [System.IO.File]::Create($OutputExePath)
    try {
        $outStream.Write($stubBytes, 0, $stubBytes.Length)
        $outStream.Write($setupBytes, 0, $setupBytes.Length)

        if ($nupkgOffset -lt 0) {
            $nupkgOffset = $outStream.Position
            $outStream.Write($nupkgBytes, 0, $nupkgBytes.Length)
        }

        $magicBytes = [System.Text.Encoding]::ASCII.GetBytes("CCSETUP2")
        $outStream.Write($magicBytes, 0, 8)
        $outStream.Write([System.BitConverter]::GetBytes($setupOffset), 0, 8)
        $outStream.Write([System.BitConverter]::GetBytes($setupLength), 0, 8)
        $outStream.Write([System.BitConverter]::GetBytes($nupkgOffset), 0, 8)
        $outStream.Write([System.BitConverter]::GetBytes($nupkgLength), 0, 8)
        $outStream.Flush()
    } finally {
        $outStream.Dispose()
    }

    $size = (Get-Item $OutputExePath).Length
    Write-Host "Built smart single-EXE installer: $OutputExePath ($size bytes)"
} finally {
    if (Test-Path $tempStub) {
        Remove-Item $tempStub -Force -ErrorAction SilentlyContinue
    }
}
