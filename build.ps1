param(
    [string]$DotNet = 'dotnet',
    [string]$InnoCompiler = ''
)
# Compila a ClickKey 2.0: publicação autónoma win-x64, testes, pacote de código, pacote portátil,
# instalador Inno Setup e SHA256SUMS.txt. Funciona em Windows PowerShell 5.1 e PowerShell 7.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    & '.\src\ClickKey\Assets\Generate-Icon.ps1'
    if (Test-Path '.\publish') { Remove-Item '.\publish' -Recurse -Force }
    & $DotNet publish '.\src\ClickKey\ClickKey.csproj' -c Release -r win-x64 --self-contained true -o '.\publish' -p:PublishReadyToRun=false "-p:RestoreConfigFile=$PSScriptRoot\NuGet.Config"
    if ($LASTEXITCODE -ne 0) { throw 'Falhou a compilação.' }
    New-Item -ItemType Directory -Path '.\validacao', '.\entrega', '.\publish\licencas-terceiros' -Force | Out-Null

    $report = Join-Path $PSScriptRoot 'validacao\testes.json'
    $testProcess = Start-Process '.\publish\ClickKey.exe' -ArgumentList '--self-test','--report',('"' + $report + '"') -WindowStyle Hidden -PassThru -Wait
    if ($testProcess.ExitCode -ne 0) { throw 'Falharam os testes. Consulta validacao\testes.json.' }
    $summary = Get-Content $report -Raw -Encoding UTF8 | ConvertFrom-Json
    Write-Host ("Testes internos: {0}, falhas: {1} (dos quais {2} da v02)." -f $summary.tests, $summary.failures, $summary.v02Tests)

    Copy-Item '.\LICENSE.txt','.\ATRIBUICOES.txt','.\LEIA-ME.txt' -Destination '.\publish' -Force
    Copy-Item '.\licencas-terceiros\*' -Destination '.\publish\licencas-terceiros' -Force

    # O pacote de código é montado com caminhos explícitos, sem bin/obj nem ferramentas descarregadas.
    $sourceZip = Join-Path $PSScriptRoot 'entrega\ClickKey_Codigo_v03.zip'
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $sourceZip) { Remove-Item -LiteralPath $sourceZip }
    $archive = [System.IO.Compression.ZipFile]::Open($sourceZip, 'Create')
    try {
        $sourceFiles = @(
            Get-ChildItem '.\src' -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
            Get-ChildItem '.\upstream-gpl', '.\licencas-terceiros', '.\installer' -Recurse -File
            Get-Item '.\build.ps1','.\BUILD.md','.\LICENSE.txt','.\ATRIBUICOES.txt','.\LEIA-ME.txt','.\NuGet.Config','.\AGENTS.md','.\REVISAO.md','.\PENDENTES.md'
        )
        $root = (Resolve-Path $PSScriptRoot).Path.TrimEnd('\') + '\'
        foreach ($file in $sourceFiles) {
            $entry = $file.FullName.Substring($root.Length).Replace('\','/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry) | Out-Null
        }
    } finally { $archive.Dispose() }
    Copy-Item -LiteralPath $sourceZip -Destination '.\publish\ClickKey_Codigo_v03.zip' -Force

    $portable = Join-Path $PSScriptRoot 'entrega\ClickKey_Portatil_v03.zip'
    if (Test-Path -LiteralPath $portable) { Remove-Item -LiteralPath $portable }
    [System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $PSScriptRoot 'publish'), $portable, 'Optimal', $false)

    if (!$InnoCompiler) {
        $innoCommand = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if ($innoCommand) { $InnoCompiler = $innoCommand.Source }
    }
    if ($InnoCompiler) {
        & $InnoCompiler '.\installer\ClickKey.iss'
        if ($LASTEXITCODE -ne 0) { throw 'Falhou a criação do instalador.' }
    } else { Write-Host 'Pacote portátil criado. Para criar o instalador, indica -InnoCompiler com o caminho de ISCC.exe.' }

    $sums = Get-ChildItem '.\entrega' -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name | ForEach-Object {
        '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
    }
    [System.IO.File]::WriteAllLines((Join-Path $PSScriptRoot 'entrega\SHA256SUMS.txt'), [string[]]$sums)
    Copy-Item '.\entrega\SHA256SUMS.txt' '.\SHA256SUMS.txt' -Force
    $sums | ForEach-Object { Write-Host $_ }
} finally { Pop-Location }
