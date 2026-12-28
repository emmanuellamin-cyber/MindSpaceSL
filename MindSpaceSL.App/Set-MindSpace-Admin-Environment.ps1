$email = Read-Host "Enter the email address for the MindSpace administrator account"
if ([string]::IsNullOrWhiteSpace($email)) { throw "Administrator email is required." }
$securePassword = Read-Host "Create a strong password for this administrator account" -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($securePassword)
try {
    $plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    $env:MINDSPACE_ADMIN_EMAIL = $email.Trim()
    $env:MINDSPACE_ADMIN_PASSWORD = $plainPassword
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    $plainPassword = $null
    $securePassword.Dispose()
}
Write-Host "Administrator bootstrap details are set for this PowerShell session." -ForegroundColor Green
Write-Host "Do not share your password or this terminal session. Start MindSpace in this same window."
