function Resolve-MobileHospital {
    param([string]$Root, [string]$Hospital, [switch]$ChooseHospital, [switch]$ListHospitals)
    if (!$Root) { $Root = Join-Path $PSScriptRoot '../branding/hospitals' }
    if ($Hospital -and ($ChooseHospital -or $ListHospitals)) { throw 'Choose one hospital selection mode.' }
    if ($ChooseHospital -or $ListHospitals) {
        $choices = @(Get-ChildItem -LiteralPath $Root -Directory | Sort-Object Name | ForEach-Object {
            Resolve-MobileHospital -Root $Root -Hospital $_.Name
        })
        Write-Host '0. 通用版'
        for ($i=0; $i -lt $choices.Count; $i++) {
            Write-Host "$($i+1). $($choices[$i].displayName) ($($choices[$i].id))"
        }
        if ($ListHospitals) { return }
        $index = Read-Host '选择医院编号'
        if ($index -notmatch '^\d+$' -or [int]$index -gt $choices.Count) { throw '无效的医院编号' }
        if ([int]$index -eq 0) { return }
        return $choices[[int]$index - 1]
    }
    if (!$Hospital) { return }
    if ($Hospital -cnotmatch '^[a-z0-9][a-z0-9-]{0,47}$') { throw 'Invalid hospital id' }
    $folder = (Resolve-Path -LiteralPath (Join-Path $Root $Hospital) -ErrorAction Stop).Path
    $cfg = Get-Content -LiteralPath (Join-Path $folder 'brand.json') -Raw -Encoding utf8 | ConvertFrom-Json
    if (!$cfg.displayName -or $cfg.hospitalKey -cnotmatch '^[a-z][a-z0-9-]{0,63}$' -or
        $cfg.logo -notmatch '^[a-z0-9_-]+\.(png|jpe?g)$' -or
        ($null -ne $cfg.aliases -and $cfg.aliases -isnot [array])) { throw "Invalid hospital config: $Hospital" }
    $bytes = [IO.File]::ReadAllBytes((Join-Path $folder $cfg.logo))
    if (!$bytes.Length -or $bytes.Length -gt 4194304) { throw 'Hospital logo must be 1 byte to 4 MB.' }
    [pscustomobject]@{
        id=$Hospital; hospitalKey=$cfg.hospitalKey; displayName=$cfg.displayName
        aliases=@($cfg.aliases | Where-Object { $_ }); logo=[Convert]::ToBase64String($bytes)
    }
}

function Write-MobileHospitalAsset {
    param([string]$GradleProject, $Brand)
    # Always overwrite the generated asset, including branded -> generic rebuilds.
    $assets = Join-Path $GradleProject 'launcher/src/main/assets'
    New-Item -Path $assets -ItemType Directory -Force | Out-Null
    $json = if ($Brand) { $Brand | ConvertTo-Json -Compress } else { '{}' }
    [IO.File]::WriteAllText((Join-Path $assets 'metaspine-hospital.json'), $json, [Text.UTF8Encoding]::new($false))
}
