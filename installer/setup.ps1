param([string]$Game, [switch]$Uninstall, [switch]$NoPause)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch {}
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
function Finish([string]$text, [int]$code) {
    Write-Host ''; Write-Host $text
    if (-not $NoPause) { [void](Read-Host 'Нажми Enter, чтобы закрыть') }
    exit $code
}
function Get-Sha([string]$file) {
    $s = [IO.File]::OpenRead($file); $h = [Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($h.ComputeHash($s)) -replace '-', '').ToLower() } finally { $s.Close() }
}
function Test-Game([string]$dir) { $dir -and (Test-Path -LiteralPath "$dir\Monstrum.exe") -and (Test-Path -LiteralPath "$dir\Monstrum_Data") }
function Find-Game {
    $dirs = @((Split-Path -Parent $here))
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if ($steam) {
        $libs = @($steam); $vdf = "$steam\steamapps\libraryfolders.vdf"
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches([IO.File]::ReadAllText($vdf), '"path"\s+"([^"]+)"')) { $libs += $m.Groups[1].Value.Replace('\\', '\') }
        }
        foreach ($l in $libs) { $dirs += ($l.TrimEnd('\', '/') + '\steamapps\common\Monstrum') }
    }
    foreach ($d in $dirs) { if (Test-Game $d) { return $d } }
}
# Патч: 4 байта метки, SHA-256 оригинала и результата, число кусков, куски (откуда, сколько), наши данные.
# Место -1 значит «взять из наших данных», остальное копируется из оригинала игрока.
function Merge-Patch([string]$src, [string]$patch, [string]$out) {
    $old = [IO.File]::OpenRead($src); $p = [IO.File]::OpenRead($patch); $new = [IO.File]::Create($out)
    try {
        $r = New-Object IO.BinaryReader $p
        [void]$r.ReadBytes(68); $count = $r.ReadInt32(); $ops = $r.ReadBytes($count * 12)
        $buf = New-Object byte[] 1048576
        for ($i = 0; $i -lt $count; $i++) {
            $from = [BitConverter]::ToInt64($ops, $i * 12); $left = [BitConverter]::ToInt32($ops, $i * 12 + 8)
            $s = $p
            if ($from -ge 0) { $s = $old; $old.Position = $from }
            while ($left -gt 0) {
                $n = $s.Read($buf, 0, [Math]::Min($left, $buf.Length))
                if ($n -le 0) { throw 'патч повреждён. Скачай архив ещё раз' }
                $new.Write($buf, 0, $n); $left -= $n
            }
        }
    } finally { $old.Close(); $p.Close(); $new.Close() }
}
function Get-Files([string]$dir) { Get-ChildItem -LiteralPath $dir -Recurse -Force | Where-Object { -not $_.PSIsContainer } }
try {
    if (-not $Game) { $Game = Find-Game }
    if (-not $Game) { $Game = Read-Host 'Игра не нашлась. Вставь путь к папке, где лежит Monstrum.exe' }
    $Game = "$Game".Trim().Trim('"')
    if (-not (Test-Game $Game)) { Finish "В папке ""$Game"" нет Monstrum.exe. Ничего не изменено." 1 }
    $Game = (Resolve-Path -LiteralPath $Game).ProviderPath.TrimEnd('\')
    Write-Host "Папка игры: $Game"
    if (Get-Process Monstrum -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path.StartsWith("$Game\", "OrdinalIgnoreCase") }) { Finish 'Игра запущена. Закрой её и запусти ещё раз.' 1 }
    $backup = "$Game\_backup_ru"
    $ours = "$Game\Monstrum_Data\MonstrumRu"
    $ourDll = "$Game\Monstrum_Data\Managed\MonstrumRu.dll"

    if ($Uninstall) {
        if (-not (Test-Path -LiteralPath $backup)) { Finish 'Резервной копии _backup_ru нет, восстанавливать нечего.' 1 }
        foreach ($f in Get-Files $backup) {
            if ($f.Name.EndsWith('.tmp')) { continue }
            Copy-Item -LiteralPath $f.FullName -Destination ($Game + $f.FullName.Substring($backup.Length)) -Force
        }
        if (Test-Path -LiteralPath $ours) { Remove-Item -LiteralPath $ours -Recurse -Force }
        if (Test-Path -LiteralPath $ourDll) { Remove-Item -LiteralPath $ourDll -Force }
        Remove-Item -LiteralPath $backup -Recurse -Force
        Finish 'Оригинальная игра восстановлена.' 0
    }

    # 1. Исходник каждого файла: оригинал из _backup_ru или нетронутый файл игры.
    Write-Host 'Проверяю файлы игры...'
    $patches = @(); $bad = @()
    foreach ($p in Get-Files "$here\patch") {
        $rel = $p.FullName.Substring("$here\patch\".Length) -replace '\.patch$', ''
        $kept = Test-Path -LiteralPath "$backup\$rel"
        $src = if ($kept) { "$backup\$rel" } else { "$Game\$rel" }
        $r = New-Object IO.BinaryReader ([IO.File]::OpenRead($p.FullName))
        try { [void]$r.ReadBytes(4); $want = ([BitConverter]::ToString($r.ReadBytes(32)) -replace '-', '').ToLower(); $result = ([BitConverter]::ToString($r.ReadBytes(32)) -replace '-', '').ToLower() } finally { $r.Close() }
        if (-not (Test-Path -LiteralPath $src)) { $bad += "$rel (нет файла)" }
        elseif ((Get-Sha $src) -ne $want) { $bad += $src.Substring($Game.Length + 1) }
        $patches += @{ Rel = $rel; Src = $src; Kept = $kept; Patch = $p.FullName; Result = $result }
    }
    if ($bad.Count) {
        Write-Host 'Эти файлы отличаются от оригинальных:'; $bad | ForEach-Object { Write-Host "  $_" }
        Finish ("Ничего не изменено. Нужна версия игры 1.5.0. В Steam: свойства игры - Установленные файлы -`n" +
                "Проверить целостность, потом запусти install.bat ещё раз.") 1
    }
    # 2. Русские файлы собираются рядом и проверяются. Пока не готовы все, игра не меняется.
    $work = "$Game\_ru_new"
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    try {
        foreach ($p in $patches) {
            Write-Host "Собираю $($p.Rel)"
            $out = "$work\$($p.Rel)"
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $out))
            Merge-Patch $p.Src $p.Patch $out
            if ((Get-Sha $out) -ne $p.Result) { throw "файл $($p.Rel) собрался с ошибкой. Скачай архив ещё раз" }
        }
        # 3. Копия оригиналов.
        Write-Host 'Сохраняю оригинальные файлы в _backup_ru...'
        foreach ($p in $patches) {
            if ($p.Kept) { continue }
            $dst = "$backup\$($p.Rel)"
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $dst))
            Copy-Item -LiteralPath $p.Src -Destination "$dst.tmp" -Force
            Move-Item -LiteralPath "$dst.tmp" -Destination $dst -Force
        }
        # 4. Установка.
        Write-Host 'Ставлю русификатор...'
        foreach ($p in $patches) { Move-Item -LiteralPath "$work\$($p.Rel)" -Destination "$Game\$($p.Rel)" -Force }
    }
    finally { if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force } }
    if (Test-Path -LiteralPath $ours) { Remove-Item -LiteralPath $ours -Recurse -Force }
    $files = "$here\files"
    foreach ($f in Get-Files $files) {
        $dst = $Game + $f.FullName.Substring($files.Length)
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $dst))
        Copy-Item -LiteralPath $f.FullName -Destination $dst -Force
    }
    Finish 'Готово, можно запускать игру. Вернуть оригинал: uninstall.bat' 0
}
catch { Finish ("Ошибка: " + $_.Exception.Message + "`nЕсли нет доступа к папке, запусти файл от имени администратора.") 1 }
