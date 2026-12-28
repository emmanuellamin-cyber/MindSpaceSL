# Dot-source this script in the same PowerShell window where you will run dotnet.
# The password is entered as a secure prompt and is not written into the project.
$securePassword = Read-Host "Enter the password for PostgreSQL user mindspace_app" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    $env:MINDSPACE_DB = "Host=localhost;Port=5432;Database=mindspace_sl;Username=mindspace_app;Password=$plainPassword"
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    Write-Host "MindSpace PostgreSQL connection configured for this PowerShell session." -ForegroundColor Green
    Write-Host "Database: mindspace_sl | User: mindspace_app | Environment: Development"
}
finally {
    if ($pointer -ne [IntPtr]::Zero) {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    }
    Remove-Variable plainPassword -ErrorAction SilentlyContinue
    Remove-Variable securePassword -ErrorAction SilentlyContinue
    Remove-Variable pointer -ErrorAction SilentlyContinue
}
