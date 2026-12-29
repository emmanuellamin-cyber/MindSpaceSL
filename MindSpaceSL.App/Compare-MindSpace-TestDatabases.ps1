param(
    [string]$BaselineDatabase = "mindspace_phase1_baseline",
    [string]$MigratedDatabase = "mindspace_phase1_test",
    [string]$Username = "postgres"
)

$ErrorActionPreference = "Stop"

$psqlCommand = Get-Command psql.exe -ErrorAction SilentlyContinue
if ($psqlCommand) {
    $psqlPath = $psqlCommand.Source
}
else {
    $psqlPath = "C:\Program Files\PostgreSQL\19\bin\psql.exe"
}
if (-not (Test-Path -LiteralPath $psqlPath)) {
    throw "psql.exe was not found. Install PostgreSQL command-line tools or update the path in this script."
}

$databaseNames = @($BaselineDatabase, $MigratedDatabase)
if ($databaseNames | Where-Object { $_ -notmatch '^[A-Za-z0-9_]+$' }) {
    throw "Database names may contain only letters, numbers and underscores."
}
if ($BaselineDatabase -eq $MigratedDatabase) {
    throw "Baseline and migrated database names must be different."
}

$tables = @(
    "AspNetUsers",
    "AspNetRoles",
    "AspNetRoleClaims",
    "AspNetUserClaims",
    "AspNetUserLogins",
    "AspNetUserRoles",
    "AspNetUserTokens",
    "Moods",
    "Resources",
    "Assessments",
    "Circles",
    "Members",
    "Posts",
    "Professionals",
    "Referrals",
    "Reports",
    "ProfessionalProfiles",
    "ChatConversations",
    "ChatMessages",
    "UserEncryptionKeys",
    "UserChatPresence",
    "UserChatSettings",
    "SafetyReports"
)

$countQueries = foreach ($table in $tables) {
    "SELECT '$table' || '|' || count(*)::text FROM public.`"$table`""
}
$countSql = $countQueries -join " UNION ALL "
$schemaSql = @"
SELECT 'COLUMN|' || table_name || '|' || column_name || '|' || data_type || '|' ||
       is_nullable || '|' || coalesce(column_default, '')
FROM information_schema.columns
WHERE table_schema = 'public'
"@ + @"
UNION ALL
SELECT 'INDEX|' || schemaname || '|' || tablename || '|' || indexname || '|' || indexdef
FROM pg_indexes
WHERE schemaname = 'public'
UNION ALL
SELECT 'CONSTRAINT|' || constraint_row.conrelid::regclass::text || '|' ||
       constraint_row.conname || '|' || pg_get_constraintdef(constraint_row.oid)
FROM pg_constraint AS constraint_row
WHERE constraint_row.connamespace = 'public'::regnamespace
ORDER BY 1
"@

$credential = Get-Credential -UserName $Username -Message "PostgreSQL account for the two isolated Phase 1 test databases"
$securePassword = $credential.GetNetworkCredential().Password
$previousPgPassword = $env:PGPASSWORD
$countSqlPath = $null
$schemaSqlPath = $null
try {
    $env:PGPASSWORD = $securePassword
    $countSqlPath = [System.IO.Path]::GetTempFileName()
    $schemaSqlPath = [System.IO.Path]::GetTempFileName()
    [System.IO.File]::WriteAllText($countSqlPath, $countSql, [System.Text.Encoding]::ASCII)
    [System.IO.File]::WriteAllText($schemaSqlPath, $schemaSql, [System.Text.Encoding]::ASCII)
    $results = @{}

    foreach ($database in $databaseNames) {
        $countOutput = & $psqlPath --no-psqlrc --no-password --host localhost --port 5432 `
            --username $credential.UserName --dbname $database --set ON_ERROR_STOP=1 `
            --tuples-only --no-align --file $countSqlPath
        if ($LASTEXITCODE -ne 0) {
            throw "Could not read aggregate counts from database '$database'."
        }

        $schemaOutput = & $psqlPath --no-psqlrc --no-password --host localhost --port 5432 `
            --username $credential.UserName --dbname $database --set ON_ERROR_STOP=1 `
            --tuples-only --no-align --file $schemaSqlPath
        if ($LASTEXITCODE -ne 0) {
            throw "Could not read schema metadata from database '$database'."
        }

        $results[$database] = @{
            Counts = @($countOutput | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
            Schema = @($schemaOutput | ForEach-Object { "$_".Trim() } | Where-Object { $_ })
        }
    }

    Write-Output "Aggregate row counts:"
    Write-Output "Table | $BaselineDatabase | $MigratedDatabase | Match"
    $countDifferences = @()
    foreach ($baselineLine in $results[$BaselineDatabase].Counts) {
        $parts = $baselineLine -split '\|', 2
        $tableName = $parts[0]
        $baselineCount = [long]$parts[1]
        $migratedLine = $results[$MigratedDatabase].Counts |
            Where-Object { $_ -like "$tableName|*" } |
            Select-Object -First 1
        if (-not $migratedLine) {
            $countDifferences += "$tableName missing in migrated database"
            Write-Output "$tableName | $baselineCount | missing | NO"
            continue
        }
        $migratedCount = [long](($migratedLine -split '\|', 2)[1])
        $matches = $baselineCount -eq $migratedCount
        Write-Output "$tableName | $baselineCount | $migratedCount | $matches"
        if (-not $matches) {
            $countDifferences += "$tableName count changed from $baselineCount to $migratedCount"
        }
    }

    $schemaDifferences = @(Compare-Object `
        -ReferenceObject $results[$BaselineDatabase].Schema `
        -DifferenceObject $results[$MigratedDatabase].Schema `
        -CaseSensitive)
    Write-Output ""
    Write-Output "Schema metadata differences (<= baseline, => migrated):"
    if ($schemaDifferences.Count -eq 0) {
        Write-Output "None"
    }
    else {
        $schemaDifferences | ForEach-Object {
            Write-Output "$($_.SideIndicator) $($_.InputObject)"
        }
    }

    if ($countDifferences.Count -gt 0) {
        throw "Row-count differences were found. Keep the existing database untouched and review the output."
    }
    if ($schemaDifferences.Count -gt 0) {
        Write-Warning "Review the listed schema differences. The migration is expected to add its history row and may widen ChatMessages.Body."
    }
    else {
        Write-Output "Aggregate counts match and schema metadata is identical."
    }
}
finally {
    if ($null -eq $previousPgPassword) {
        Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    }
    else {
        $env:PGPASSWORD = $previousPgPassword
    }
    foreach ($sqlPath in @($countSqlPath, $schemaSqlPath)) {
        if ($sqlPath -and (Test-Path -LiteralPath $sqlPath)) {
            Remove-Item -LiteralPath $sqlPath -Force
        }
    }
    $securePassword = $null
    $credential = $null
}
