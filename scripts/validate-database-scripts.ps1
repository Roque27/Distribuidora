[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$databasePath = Join-Path $repositoryRoot 'src\Distribuidora.Database'
$developmentPath = Join-Path $repositoryRoot 'src\Distribuidora.Database.Dev'
$solutionPath = Join-Path $repositoryRoot 'DistribuidoraMayorista.sln'
$namePattern = [regex]::new('^V([0-9]+)__([a-z0-9_]+)\.sql$', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
$developmentNamePattern = [regex]::new('^D([0-9]+)__([a-z0-9_]+)\.sql$', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
$errors = [System.Collections.Generic.List[string]]::new()

if (-not (Test-Path -LiteralPath $databasePath -PathType Container)) {
    $errors.Add("Database directory not found: $databasePath")
}

if (-not (Test-Path -LiteralPath $developmentPath -PathType Container)) {
    $errors.Add("Development database directory not found: $developmentPath")
}

if (-not (Test-Path -LiteralPath $solutionPath -PathType Leaf)) {
    $errors.Add("Solution not found: $solutionPath")
}

$scriptFiles = @()
$scriptEntries = @()
$registeredNames = @()

if ($errors.Count -eq 0) {
    $scriptFiles = @(Get-ChildItem -LiteralPath $databasePath -File -Filter 'V*.sql' | Sort-Object Name)
    $scriptEntries = @(
        foreach ($scriptFile in $scriptFiles) {
            $match = $namePattern.Match($scriptFile.Name)
            [PSCustomObject]@{
                Name = $scriptFile.Name
                ValidName = $match.Success
                Version = if ($match.Success) { [int]$match.Groups[1].Value } else { $null }
                Size = $scriptFile.Length
            }
        }
    )

    $invalidNames = @($scriptEntries | Where-Object { -not $_.ValidName })
    foreach ($invalidName in $invalidNames) {
        $errors.Add("Invalid SQL script name: $($invalidName.Name)")
    }

    $emptyScripts = @($scriptEntries | Where-Object { $_.Size -eq 0 })
    foreach ($emptyScript in $emptyScripts) {
        $errors.Add("SQL script is empty: $($emptyScript.Name)")
    }

    $validEntries = @($scriptEntries | Where-Object { $_.ValidName } | Sort-Object Version, Name)
    $duplicateVersions = @($validEntries | Group-Object Version | Where-Object { $_.Count -gt 1 })
    foreach ($duplicateVersion in $duplicateVersions) {
        $errors.Add("Duplicate SQL version V$('{0:D3}' -f [int]$duplicateVersion.Name): $($duplicateVersion.Group.Name -join ', ')")
    }

    $solutionText = Get-Content -LiteralPath $solutionPath -Raw
    $solutionPattern = '(?im)^\s*src[\\/]Distribuidora\.Database[\\/](?<name>V[0-9]+__[a-z0-9_]+\.sql)\s*='
    $registeredNames = @(
        [regex]::Matches($solutionText, $solutionPattern) |
            ForEach-Object { $_.Groups['name'].Value }
    )

    $validNames = @($validEntries | Select-Object -ExpandProperty Name)
    $missingNames = @($validNames | Where-Object { $_ -notin $registeredNames })
    foreach ($missingName in $missingNames) {
        $errors.Add("SQL script is not registered in the solution: $missingName")
    }

    $orphanedNames = @($registeredNames | Where-Object { $_ -notin $validNames })
    foreach ($orphanedName in $orphanedNames) {
        $errors.Add("Solution item does not match a SQL script: $orphanedName")
    }

    $duplicateSolutionNames = @($registeredNames | Group-Object | Where-Object { $_.Count -gt 1 })
    foreach ($duplicateSolutionName in $duplicateSolutionNames) {
        $errors.Add("SQL script is registered more than once: $($duplicateSolutionName.Name)")
    }

    Write-Output "Discovered SQL scripts: $($validEntries.Count)"
    foreach ($validEntry in $validEntries) {
        Write-Output ("- {0} (V{1:D3})" -f $validEntry.Name, $validEntry.Version)
    }
    Write-Output "Registered SQL solution items: $($registeredNames.Count)"

    # Los scripts de desarrollo viven fuera de la cadena versionada, usan prefijo D
    # y nunca se registran en schema_versions.
    $developmentFiles = @(Get-ChildItem -LiteralPath $developmentPath -File -Filter '*.sql' | Sort-Object Name)

    $versionedInDevelopment = @($developmentFiles | Where-Object { $namePattern.IsMatch($_.Name) })
    foreach ($versionedFile in $versionedInDevelopment) {
        $errors.Add("Development script uses the versioned V prefix and would be picked up by the migrator: $($versionedFile.Name)")
    }

    $invalidDevelopmentNames = @($developmentFiles | Where-Object { -not $developmentNamePattern.IsMatch($_.Name) })
    foreach ($invalidDevelopmentName in $invalidDevelopmentNames) {
        $errors.Add("Invalid development script name: $($invalidDevelopmentName.Name). Expected DNNN__description.sql")
    }

    $emptyDevelopmentScripts = @($developmentFiles | Where-Object { $_.Length -eq 0 })
    foreach ($emptyDevelopmentScript in $emptyDevelopmentScripts) {
        $errors.Add("Development script is empty: $($emptyDevelopmentScript.Name)")
    }

    $developmentSolutionPattern = '(?im)^\s*src[\\/]Distribuidora\.Database\.Dev[\\/](?<name>D[0-9]+__[a-z0-9_]+\.sql)\s*='
    $registeredDevelopmentNames = @(
        [regex]::Matches($solutionText, $developmentSolutionPattern) |
            ForEach-Object { $_.Groups['name'].Value }
    )

    $developmentNames = @($developmentFiles | Where-Object { $developmentNamePattern.IsMatch($_.Name) } | Select-Object -ExpandProperty Name)
    $missingDevelopmentNames = @($developmentNames | Where-Object { $_ -notin $registeredDevelopmentNames })
    foreach ($missingDevelopmentName in $missingDevelopmentNames) {
        $errors.Add("Development script is not registered in the solution: $missingDevelopmentName")
    }

    $orphanedDevelopmentNames = @($registeredDevelopmentNames | Where-Object { $_ -notin $developmentNames })
    foreach ($orphanedDevelopmentName in $orphanedDevelopmentNames) {
        $errors.Add("Solution item does not match a development script: $orphanedDevelopmentName")
    }

    Write-Output "Discovered development scripts: $($developmentNames.Count)"
    foreach ($developmentName in $developmentNames) {
        Write-Output "- $developmentName"
    }
}

if ($errors.Count -gt 0) {
    Write-Error (($errors | ForEach-Object { "- $_" }) -join [Environment]::NewLine)
    exit 1
}

Write-Output 'Database script validation passed.'