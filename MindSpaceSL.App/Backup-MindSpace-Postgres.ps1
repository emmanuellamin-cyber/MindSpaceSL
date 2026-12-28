param(
    [string]$OutputFile = "$env:USERPROFILE\Desktop\mindspace_sl_phase1_backup.backup"
)

$pgTools = "C:\Program Files\PostgreSQL\19\bin"
$pgDump = Join-Path $pgTools "pg_dump.exe"
$psql = Join-Path $pgTools "psql.exe"

if (-not (Test-Path $pgDump)) {
    throw "PostgreSQL 19 pg_dump.exe was not found at $pgDump."
}

$securePassword = Read-Host "Enter the password for PostgreSQL user mindspace_app" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)

try {
    $plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    $previousPassword = $env:PGPASSWORD
    $env:PGPASSWORD = $plainPassword

    if (Test-Path $OutputFile) {
        throw "The backup file already exists: $OutputFile. Choose a new filename to avoid overwriting it."
    }

    $outputDirectory = Split-Path -Parent $OutputFile
    if (-not (Test-Path $outputDirectory)) {
        New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
    }

    & $psql "-h" "localhost" "-p" "5432" "-U" "mindspace_app" "-d" "mindspace_sl" "-v" "ON_ERROR_STOP=1" "-c" "SELECT 1;"
    if ($LASTEXITCODE -ne 0) {
        throw "PostgreSQL connectivity verification failed."
    }

    & $pgDump "-h" "localhost" "-p" "5432" "-U" "mindspace_app" "-d" "mindspace_sl" "-F" "c" "-b" "-v" "-f" $OutputFile
    if ($LASTEXITCODE -ne 0) {
        throw "PostgreSQL backup failed."
    }

    if (-not (Test-Path $OutputFile) -or (Get-Item $OutputFile).Length -eq 0) {
        throw "The backup file was not created or is empty."
    }

    Write-Host "Verified database connectivity." -ForegroundColor Green
    Write-Host "Backup created: $OutputFile" -ForegroundColor Green
}
finally {
    if ($pointer -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    }
    if ($null -ne $previousPassword) {
        $env:PGPASSWORD = $previousPassword
    } else {
        Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    }
    Remove-Variable plainPassword -ErrorAction SilentlyContinue
    $securePassword.Dispose()
    Remove-Variable securePassword -ErrorAction SilentlyContinue
    Remove-Variable pointer -ErrorAction SilentlyContinue
}
