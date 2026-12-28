#Requires -Version 7
<#
.SYNOPSIS
    Generates a structured, colour-coded sample library (library.json + settings.json) for testing RDPManager.
.DESCRIPTION
    The test library of Debug builds and of the "sample data" in the zip; deterministic (seed 4242).
    Realistic part: Sites, Cloud, End-user computing, Customers, Lab. Stress part: Global infrastructure (8 levels deep),
    Deep nesting (16 levels), Large folder (300 rows), Colours and icons (every colour with every icon), Long names,
    Connection states (hosts that fail in different ways) and empty folders.
    Colour marks meaning only:
      - Connections: icon + palette colour by role (DC blue shield, SQL purple database, APP teal apps,
        WEB lime globe, FS orange building, RDS indigo desktop, JUMP red lock, MGMT grey gear).
      - Environment folders: Production red, Staging orange, Test green (risk).
      - Sites, areas and regions stay neutral.
    Stored colours are the v1-compatible palette values; the app renders a tuned variant per theme.
    Names are short and unique: VIE-SQL-01 (production), VIE-SQL-S01 (staging), VIE-SQL-T01 (test).
    All hosts use reserved example domains (RFC 2606); those in "Connection states" fail on purpose.
    No passwords are created: every connection asks for credentials (user name pre-filled).
.PARAMETER Small
    Only the realistic part (samples/demo): the library to try the app with, and of the pictures in the documentation.
.EXAMPLE
    pwsh tools/New-SampleLibrary.ps1 -OutputDirectory samples/demo -Small
.EXAMPLE
    pwsh tools/New-SampleLibrary.ps1 -OutputDirectory samples/large
#>
param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Seed = 4242,
    [switch] $Small
)
$ErrorActionPreference = 'Stop'
$rng = [System.Random]::new($Seed)
function NewId { [guid]::new([byte[]]($(for ($i = 0; $i -lt 16; $i++) { [byte]$rng.Next(256) }))).ToString() }

$folders = [System.Collections.Generic.List[object]]::new()
$connections = [System.Collections.Generic.List[object]]::new()

function Add-Folder([string] $name, [string] $parentId, [string] $color, [hashtable] $overrides) {
    $f = [ordered]@{ id = (NewId); name = $name; parentId = $null; color = $null; overrides = @{} }
    if ($parentId) { $f.parentId = $parentId }
    if ($color) { $f.color = $color }
    if ($overrides) { $f.overrides = $overrides }
    $folders.Add($f)
    return $f.id
}

function Add-Connection {
    param([string] $Name, [string] $HostName, [string] $FolderId, [string] $Color,
          # The app rejects a library with an unknown icon.
          [ValidateSet('Desktop', 'Laptop', 'DesktopMac', 'Cloud', 'Globe', 'Person', 'Folder', 'Settings', 'Flash', 'Code',
              'Star', 'PlugConnected', 'Apps', 'CloudArchive', 'Tag', 'Home', 'Shield', 'Lock', 'Database', 'Building')]
          [string] $Icon = 'Desktop',
          [string[]] $Tags, [string] $User, [string] $Domain, [int] $Port = 3389, [switch] $Favorite, [hashtable] $Overrides)
    $connections.Add([ordered]@{
        id = (NewId); name = $Name; host = $HostName; port = $Port
        folderId = if ($FolderId) { $FolderId } else { $null }
        userName = if ($User) { $User } else { $null }
        domain = if ($Domain) { $Domain } else { $null }
        tags = @($Tags); isFavorite = [bool]$Favorite; icon = $Icon; iconColor = if ($Color) { $Color } else { $null }
        credential = @{ source = 'Prompt' }
        overrides = if ($Overrides) { $Overrides } else { @{} }
    })
}

# Role catalogue: icon + colour carry the meaning.
$roles = [ordered]@{
    DC   = @{ Icon = 'Shield';   Color = '#0078D4'; Prd = 2; Stg = 0; Tst = 1 }
    SQL  = @{ Icon = 'Database'; Color = '#8764B8'; Prd = 3; Stg = 2; Tst = 2 }
    APP  = @{ Icon = 'Apps';     Color = '#00B7C3'; Prd = 4; Stg = 2; Tst = 3 }
    WEB  = @{ Icon = 'Globe';    Color = '#6EB22F'; Prd = 3; Stg = 2; Tst = 2 }
    FS   = @{ Icon = 'Building'; Color = '#FF8C00'; Prd = 2; Stg = 0; Tst = 1 }
    RDS  = @{ Icon = 'Desktop';  Color = '#6B69D6'; Prd = 3; Stg = 1; Tst = 1 }
    JUMP = @{ Icon = 'Lock';     Color = '#E81123'; Prd = 1; Stg = 0; Tst = 0 }
    MGMT = @{ Icon = 'Settings'; Color = '#9E9E9E'; Prd = 2; Stg = 0; Tst = 1 }
}
$environments = @(
    @{ Key = 'Prd'; Name = 'Production'; Code = 'prd'; Suffix = '';  Color = '#E81123'; Overrides = @{ redirectPrinters = $false; serverAuthentication = 'Require' } }
    @{ Key = 'Stg'; Name = 'Staging';    Code = 'stg'; Suffix = 'S'; Color = '#FF8C00'; Overrides = @{} }
    @{ Key = 'Tst'; Name = 'Test';       Code = 'tst'; Suffix = 'T'; Color = '#107C10'; Overrides = @{ redirectClipboard = $true } }
)
$sites = @(
    @{ Code = 'VIE'; Name = 'Vienna';    Color = '#0078D4'; Envs = 'Prd', 'Stg', 'Tst' }
    @{ Code = 'MUC'; Name = 'Munich';    Color = '#6EB22F'; Envs = 'Prd', 'Tst' }
    @{ Code = 'ZRH'; Name = 'Zurich';    Color = '#8764B8'; Envs = 'Prd', 'Tst' }
    @{ Code = 'NYC'; Name = 'New York';  Color = '#FF8C00'; Envs = 'Prd', 'Stg' }
    @{ Code = 'SIN'; Name = 'Singapore'; Color = '#00B7C3'; Envs = 'Prd' }
)
$primarySites = 'VIE', 'MUC'
$expanded = [System.Collections.Generic.List[string]]::new()   # opened on first start: Sites > Vienna > Production

# --- Sites / environments / role servers ---
$sitesRoot = Add-Folder 'Sites' $null $null $null
$expanded.Add($sitesRoot)
foreach ($site in $sites) {
    $siteId = Add-Folder ('{0} ({1})' -f $site.Name, $site.Code) $sitesRoot $null $null
    if ($site.Code -eq 'VIE') { $expanded.Add($siteId) }
    foreach ($env in $environments | Where-Object { $_.Key -in $site.Envs }) {
        $envId = Add-Folder $env.Name $siteId $env.Color $env.Overrides
        if ($site.Code -eq 'VIE' -and $env.Key -eq 'Prd') { $expanded.Add($envId) }
        foreach ($roleName in $roles.Keys) {
            $role = $roles[$roleName]
            for ($i = 1; $i -le $role[$env.Key]; $i++) {
                $name = '{0}-{1}-{2}{3:00}' -f $site.Code, $roleName, $env.Suffix, $i
                $hostName = ('{0}-{1}-{2}-{3:00}.corp.example' -f $site.Code, $roleName, $env.Code, $i).ToLowerInvariant()
                $fav = $env.Key -eq 'Prd' -and $i -eq 1 -and $site.Code -in $primarySites -and $roleName -in 'DC', 'JUMP', 'SQL'
                $ov = if ($roleName -eq 'DC') { @{ connectToConsole = $true } } else { $null }
                Add-Connection -Name $name -HostName $hostName -FolderId $envId -Icon $role.Icon -Color $role.Color `
                    -Tags @($site.Code.ToLowerInvariant(), $env.Code, $roleName.ToLowerInvariant()) -User 'admin' -Domain 'CORP' -Favorite:$fav -Overrides $ov
            }
        }
    }
}

# --- Cloud: Azure (cyan) and AWS (orange), each behind its RD gateway ---
$cloud = Add-Folder 'Cloud' $null $null $null
$azure = Add-Folder 'Azure' $cloud $null @{ gatewayHost = 'rdgw.azure.example'; gatewayPort = 443 }
foreach ($region in @(@{ Name = 'West Europe'; Code = 'weu' }, @{ Name = 'North Europe'; Code = 'neu' }, @{ Name = 'East US'; Code = 'eus' })) {
    $regionId = Add-Folder $region.Name $azure $null $null
    $n = 0
    foreach ($kind in @(@{ R = 'avd'; Icon = 'Apps'; Color = '#00B7C3'; Count = 3 }, @{ R = 'app'; Icon = 'Cloud'; Color = '#0078D4'; Count = 2 }, @{ R = 'sql'; Icon = 'Database'; Color = '#8764B8'; Count = 1 })) {
        for ($i = 1; $i -le $kind.Count; $i++) {
            $name = 'az-{0}-{1}-{2:00}' -f $region.Code, $kind.R, $i
            Add-Connection -Name $name -HostName "$name.cloud.example" -FolderId $regionId -Icon $kind.Icon -Color $kind.Color -Tags @('azure', $region.Code, $kind.R) -User 'azadmin' -Domain 'CLOUD'
        }
    }
}
$aws = Add-Folder 'AWS' $cloud $null @{ gatewayHost = 'rdgw.aws.example'; gatewayPort = 8443 }
foreach ($region in @(@{ Name = 'eu-central-1'; Count = 4 }, @{ Name = 'us-east-1'; Count = 3 })) {
    $regionId = Add-Folder $region.Name $aws $null $null
    for ($i = 1; $i -le $region.Count; $i++) {
        $name = 'ec2-{0}-win-{1:00}' -f ($region.Name -replace '-', ''), $i
        Add-Connection -Name $name -HostName "$name.aws.example" -FolderId $regionId -Icon 'Cloud' -Color '#FF8C00' -Tags @('aws', $region.Name) -User 'Administrator'
    }
}

# --- End-user computing: VDI pools (purple) and admin workstations (grey) ---
$euc = Add-Folder 'End-user computing' $null $null $null
foreach ($pool in @(@{ Name = 'Finance'; Code = 'FIN' }, @{ Name = 'Engineering'; Code = 'ENG' }, @{ Name = 'Support'; Code = 'SUP' })) {
    $poolId = Add-Folder ('VDI {0}' -f $pool.Name) $euc $null $null
    for ($i = 1; $i -le 5; $i++) {
        Add-Connection -Name ('VDI-{0}-{1:000}' -f $pool.Code, $i) -HostName ('vdi-{0}-{1:000}.vdi.example' -f $pool.Code.ToLowerInvariant(), $i) -FolderId $poolId -Icon 'Person' -Color '#6B69D6' -Tags @('vdi', $pool.Code.ToLowerInvariant()) -Domain 'CORP'
    }
}
$ws = Add-Folder 'Admin workstations' $euc $null @{ redirectClipboard = $true }
foreach ($person in 'anna.berger', 'lukas.huber', 'sophie.wagner', 'david.mueller', 'lea.schmid', 'jonas.fischer') {
    Add-Connection -Name ('PAW {0}' -f (($person -split '\.') | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1) }) -join ' ') -HostName ('paw-{0}.corp.example' -f ($person -replace '\.', '-')) -FolderId $ws -Icon 'Laptop' -Color '#9E9E9E' -Tags @('paw') -User $person -Domain 'CORP'
}

# --- Customers: one colour each ---
$customers = Add-Folder 'Customers' $null $null $null
foreach ($customer in @(
        @{ Name = 'Alpine Logistics'; Code = 'ALP'; Color = '#0078D4' },
        @{ Name = 'Blue Lake Energy'; Code = 'BLE'; Color = '#00B7C3' },
        @{ Name = 'Contoso Retail';   Code = 'CON'; Color = '#6EB22F' },
        @{ Name = 'Danube Health';    Code = 'DAN'; Color = '#E81123' })) {
    $cid = Add-Folder $customer.Name $customers $null $null
    $slug = ($customer.Name -replace ' ', '').ToLowerInvariant()
    foreach ($r in @(@{ R = 'DC'; Count = 1 }, @{ R = 'APP'; Count = 2 }, @{ R = 'SQL'; Count = 1 }, @{ R = 'RDS'; Count = 2 })) {
        for ($i = 1; $i -le $r.Count; $i++) {
            $role = $roles[$r.R]
            Add-Connection -Name ('{0}-{1}-{2:00}' -f $customer.Code, $r.R, $i) -HostName ('{0}-{1:00}.{2}.example' -f $r.R.ToLowerInvariant(), $i, $slug) -FolderId $cid -Icon $role.Icon -Color $role.Color -Tags @('customer', $customer.Code.ToLowerInvariant()) -User 'svc-rdp' -Domain $customer.Code
        }
    }
}

# --- Lab (grey, relaxed defaults) ---
$lab = Add-Folder 'Lab' $null $null @{ serverAuthentication = 'Warn'; redirectPrinters = $true }
for ($i = 1; $i -le 8; $i++) {
    Add-Connection -Name ('LAB-VM-{0:00}' -f $i) -HostName ('lab-vm-{0:00}.lab.example' -f $i) -FolderId $lab -Icon 'Code' -Color '#486860' -Tags @('lab') -User 'labuser' -Domain 'LAB' -Port ($(if ($i % 3 -eq 0) { 3390 } else { 3389 }))
}

if (-not $Small) {
# --- Global infrastructure: region > country > city > data centre > environment > tier, coloured by region, risk and tier ---
$global = Add-Folder 'Global infrastructure' $null '#6B69D6' $null
$regions = @(
    @{ Name = 'Europe, Middle East and Africa'; Color = '#0078D4'; Countries = @(
        @{ Name = 'Austria'; Cities = @{ Name = 'Vienna'; Code = 'VIE' }, @{ Name = 'Graz'; Code = 'GRZ' } }
        @{ Name = 'Germany'; Cities = @{ Name = 'Munich'; Code = 'MUC' }, @{ Name = 'Frankfurt am Main'; Code = 'FRA' } }) }
    @{ Name = 'Americas'; Color = '#FF8C00'; Countries = @(
        @{ Name = 'United States'; Cities = @{ Name = 'New York'; Code = 'NYC' }, @{ Name = 'Dallas'; Code = 'DFW' } }
        @{ Name = 'Brazil'; Cities = @{ Name = 'São Paulo'; Code = 'GRU' }, @{ Name = 'Rio de Janeiro'; Code = 'GIG' } }) }
    @{ Name = 'Asia Pacific'; Color = '#00B7C3'; Countries = @(
        @{ Name = 'Japan'; Cities = @{ Name = 'Tokyo'; Code = 'HND' }, @{ Name = 'Osaka'; Code = 'KIX' } }
        @{ Name = 'Australia'; Cities = @{ Name = 'Sydney'; Code = 'SYD' }, @{ Name = 'Melbourne'; Code = 'MEL' } }) }
)
$tiers = @(
    @{ Name = 'Web tier'; Color = '#6EB22F'; Role = 'WEB' }
    @{ Name = 'Application tier'; Color = '#0099BC'; Role = 'APP' }
    @{ Name = 'Data tier'; Color = '#8764B8'; Role = 'SQL' }
)
foreach ($region in $regions) {
    $regionId = Add-Folder $region.Name $global $region.Color $null
    foreach ($country in $region.Countries) {
        $countryId = Add-Folder $country.Name $regionId $null $null
        foreach ($city in $country.Cities) {
            $cityId = Add-Folder $city.Name $countryId $null $null
            $dc = Add-Folder "Data centre $($city.Code)1" $cityId '#486860' $null
            $first = $city.Code -eq 'VIE'
            foreach ($env in $environments) {
                $envId = Add-Folder $env.Name $dc $env.Color $env.Overrides
                foreach ($tier in $tiers) {
                    $tierId = Add-Folder $tier.Name $envId $tier.Color $null
                    if ($first) { foreach ($id in $global, $regionId, $countryId, $cityId, $dc, $envId, $tierId) { $expanded.Add($id) }; $first = $false }
                    foreach ($i in 1..3) {
                        $name = '{0}1-{1}-{2}-{3:00}' -f $city.Code, $env.Code.ToUpperInvariant(), $tier.Role, $i
                        Add-Connection -Name $name -HostName "$($name.ToLowerInvariant()).global.example" -FolderId $tierId -Icon $roles[$tier.Role].Icon -Color $roles[$tier.Role].Color `
                            -Tags @('global', $city.Code.ToLowerInvariant(), $env.Code) -User 'admin' -Domain 'GLOBAL'
                    }
                }
            }
        }
    }
}

# --- Deep nesting: 16 levels, one connection at each ---
$palette = '#0078D4', '#0099BC', '#00B7C3', '#107C10', '#6EB22F', '#FF8C00', '#E81123', '#E3008C', '#8764B8', '#6B69D6', '#486860', '#9E9E9E'
$parent = $null
foreach ($level in 1..16) {
    $parent = Add-Folder ($(if ($level -eq 1) { 'Deep nesting' } else { 'Level {0:00}' -f $level })) $parent $palette[($level - 1) % $palette.Count] $null
    Add-Connection -Name ('DEEP-{0:00}' -f $level) -HostName ('deep-{0:00}.test.example' -f $level) -FolderId $parent -Icon 'Desktop' -Tags @('deep')
}

# --- One folder with many rows ---
$large = Add-Folder 'Large folder' $null '#0099BC' $null
foreach ($i in 1..300) {
    Add-Connection -Name ('FARM-{0:000}' -f $i) -HostName ('farm-{0:000}.test.example' -f $i) -FolderId $large -Icon 'Desktop' -Color $palette[$i % $palette.Count] -Tags @('farm') -User 'admin'
}

# --- Every icon in every colour ---
$icons = 'Desktop', 'Laptop', 'DesktopMac', 'Cloud', 'Globe', 'Person', 'Folder', 'Settings', 'Flash', 'Code', 'Star', 'PlugConnected', 'Apps', 'CloudArchive', 'Tag', 'Home', 'Shield', 'Lock', 'Database', 'Building'
$colours = 'Blue', 'Cyan', 'Teal', 'Green', 'Lime', 'Orange', 'Red', 'Magenta', 'Purple', 'Indigo', 'Slate', 'Grey'
$all = Add-Folder 'Colours and icons' $null '#E3008C' $null
for ($c = 0; $c -lt $colours.Count; $c++) {
    $cid = Add-Folder $colours[$c] $all $palette[$c] $null
    foreach ($icon in $icons) {
        Add-Connection -Name "$($colours[$c]) $icon" -HostName "$($colours[$c])-$icon.test.example".ToLowerInvariant() -FolderId $cid -Icon $icon -Color $palette[$c] -Tags @('colours')
    }
}

# --- Names that don't fit or are unusual ---
$long = Add-Folder 'Long names' $null '#6EB22F' $null
$longer = Add-Folder 'Shared application servers for the finance, controlling and human resources departments' $long '#FF8C00' $null
foreach ($name in 'Primary database server of the enterprise resource planning system, Vienna data centre, production', 'WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW',
    'Zürich – Büro Süd (Straße 12)', '東京データセンター 01', 'خادم الاختبار', 'a', 'Name & <symbols> "quoted" 100% _under_score') {
    Add-Connection -Name $name -HostName ('a-very-long-host-name-{0:000}.department.division.region.subsidiary.corporation.example' -f $connections.Count) -FolderId $longer -Icon 'Tag' -Color '#0078D4' `
        -Tags @('long') -User 'a.very.long.user.name.for.testing' -Domain 'SUBSIDIARY-CORPORATION'
}

# --- Every way a connection can fail without a server ---
$states = Add-Folder 'Connection states' $null '#E81123' $null
Add-Connection -Name 'Refused port' -HostName '127.0.0.1' -Port 1 -FolderId $states -Icon 'Flash' -Color '#E81123' -Tags @('state') -User 'test' -Favorite
Add-Connection -Name 'Unknown host' -HostName 'no-such-host.invalid' -FolderId $states -Icon 'Flash' -Color '#FF8C00' -Tags @('state') -User 'test'
Add-Connection -Name 'No answer (times out)' -HostName '192.0.2.1' -FolderId $states -Icon 'Flash' -Color '#FF8C00' -Tags @('state') -User 'test'
Add-Connection -Name 'Unknown gateway' -HostName 'server.test.example' -FolderId $states -Icon 'Globe' -Color '#8764B8' -Tags @('state') -User 'test' -Overrides @{ gatewayHost = 'no-gateway.invalid'; gatewayPort = 443 }
Add-Connection -Name 'IPv6 address' -HostName '2001:db8::1' -FolderId $states -Icon 'Globe' -Color '#0078D4' -Tags @('state')
Add-Connection -Name 'No user name' -HostName 'nobody.test.example' -FolderId $states -Icon 'Person' -Tags @('state')

$empty = Add-Folder 'Empty folders' $null $null $null
foreach ($i in 0..2) { [void](Add-Folder "Empty $($i + 1)" $empty $palette[$i * 4] $null) }

# --- Top level ---
Add-Connection -Name 'Top-level server' -HostName 'top-level.test.example' -Tags @('test') -User 'test'
}

$library = [ordered]@{ schemaVersion = 1; folders = $folders; connections = $connections; storedCredentials = @() }
$tabs = @('VIE-DC-01', 'VIE-SQL-01', 'MUC-JUMP-01', 'Refused port', 'Unknown host') | ForEach-Object { $name = $_; ($connections | Where-Object { $_.name -eq $name } | Select-Object -First 1).id } | Where-Object { $_ }
$settings = [ordered]@{ schemaVersion = 1; theme = 'Dark'; expandedFolders = $expanded; openTabs = $tabs }

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$library | ConvertTo-Json -Depth 8 -Compress | Set-Content -Path (Join-Path $OutputDirectory 'library.json') -Encoding utf8NoBOM
$settings | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutputDirectory 'settings.json') -Encoding utf8NoBOM
Write-Host ("Sample library: {0} folders, {1} connections ({2} favourites) -> {3}" -f $folders.Count, $connections.Count, ($connections | Where-Object { $_.isFavorite }).Count, (Resolve-Path $OutputDirectory))
