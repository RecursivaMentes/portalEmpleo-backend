# Ejecutar desde la raiz del repositorio indicado. No realiza commits ni push.
$ErrorActionPreference = 'Stop'
$branch = [string](git branch --show-current)
if ($LASTEXITCODE -ne 0 -or $branch -ne 'luciano-beizo') { throw 'La rama activa debe ser luciano-beizo.' }
$remote = [string](git remote get-url origin)
if ($LASTEXITCODE -ne 0 -or $remote -notmatch 'portalEmpleo-backend(?:\.git)?/?$') { throw 'Repositorio incorrecto.' }
if (!(Test-Path -LiteralPath 'src' -PathType Container)) { throw 'Ejecutar desde la raiz del repositorio.' }
$original = @{}
$pendientes = @{}
$codificacion = New-Object System.Text.UTF8Encoding($false)
$codificacionBom = New-Object System.Text.UTF8Encoding($true)
function Get-Target([string]$path) {
    if ($pendientes.ContainsKey($path)) { return [string]$pendientes[$path] }
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "No existe $path" }
    $absolute = (Resolve-Path -LiteralPath $path).Path
    $bytes = [IO.File]::ReadAllBytes($absolute)
    $texto = [IO.File]::ReadAllText($absolute)
    $original[$path] = @{ Bytes = $bytes; CRLF = $texto.Contains("`r`n"); BOM = ($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191) }
    $pendientes[$path] = $texto.Replace("`r`n", "`n").Replace("`r", "`n")
    return [string]$pendientes[$path]
}
function Patch-Text([string]$path, [string]$old, [string]$new, [int]$expected = 1) {
    $texto = Get-Target $path
    $old = $old.Replace("`r`n", "`n")
    $new = $new.Replace("`r`n", "`n")
    $pos = 0; $count = 0
    while (($index = $texto.IndexOf($old, $pos, [StringComparison]::Ordinal)) -ge 0) { $count++; $pos = $index + $old.Length }
    if ($count -ne $expected) { throw "Cambio no aplicado: $path. Se esperaban $expected coincidencias, se encontraron $count. No se escribio ningun archivo. Revisar la version local. Ancla: $($old.Substring(0, [Math]::Min(150, $old.Length)))" }
    $pendientes[$path] = $texto.Replace($old, $new)
}
function Replace-Target([string]$path, [string]$new) {
    $null = Get-Target $path
    $pendientes[$path] = $new.Replace("`r`n", "`n") + "`n"
}
function New-Target([string]$path, [string]$new) {
    if ((Test-Path -LiteralPath $path) -or $pendientes.ContainsKey($path)) { throw "Ya existe $path. No se sobrescribe." }
    $pendientes[$path] = $new.Replace("`r`n", "`n") + "`n"
}
function Write-Targets {
    $escritos = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($path in ($pendientes.Keys | Sort-Object)) {
            $absolute = Join-Path (Get-Location).Path $path
            $dir = Split-Path -Parent $absolute
            if (!(Test-Path -LiteralPath $dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
            $escritos.Add($path)
            $texto = [string]$pendientes[$path]
            $encoding = $codificacion
            if ($original.ContainsKey($path)) {
                if ($original[$path].CRLF) { $texto = $texto.Replace("`n", "`r`n") }
                if ($original[$path].BOM) { $encoding = $codificacionBom }
            }
            [IO.File]::WriteAllText($absolute, $texto, $encoding)
        }
    } catch {
        foreach ($path in $escritos) {
            $absolute = Join-Path (Get-Location).Path $path
            if ($original.ContainsKey($path)) { [IO.File]::WriteAllBytes($absolute, $original[$path].Bytes) }
            elseif (Test-Path -LiteralPath $absolute) { Remove-Item -LiteralPath $absolute -Force }
        }
        throw
    }
    Write-Host 'Archivos modificados o agregados:' -ForegroundColor Green
    foreach ($path in ($pendientes.Keys | Sort-Object)) { Write-Host "  $path" }
    git diff --stat
    git status --short
    Write-Host 'No se realizo commit ni push. Revisar y validar antes de subir.' -ForegroundColor Cyan
}


# Corrige secuencias de UTF-8 mal interpretadas y frases visibles verificadas.
$mapa = @{
    # Secuencias construidas con puntos de codigo para evitar comillas tipograficas en PowerShell.
    (([string][char]0x00C3) + [char]0x00A1) = [string][char]0x00E1
    (([string][char]0x00C3) + [char]0x00A9) = [string][char]0x00E9
    (([string][char]0x00C3) + [char]0x00AD) = [string][char]0x00ED
    (([string][char]0x00C3) + [char]0x00B3) = [string][char]0x00F3
    (([string][char]0x00C3) + [char]0x00BA) = [string][char]0x00FA
    (([string][char]0x00C3) + [char]0x00B1) = [string][char]0x00F1
    (([string][char]0x00C3) + [char]0x00BC) = [string][char]0x00FC
    (([string][char]0x00C3) + [char]0x0081) = [string][char]0x00C1
    (([string][char]0x00C3) + [char]0x2030) = [string][char]0x00C9
    (([string][char]0x00C3) + [char]0x201C) = [string][char]0x00D3
    (([string][char]0x00C3) + [char]0x2018) = [string][char]0x00D1
    (([string][char]0x00C2) + [char]0x00B7) = [string][char]0x00B7
    (([string][char]0x00C2) + [char]0x00BF) = [string][char]0x00BF
    (([string][char]0x00C2) + [char]0x00A1) = [string][char]0x00A1
    (([string][char]0x00E2) + [char]0x20AC + [char]0x201C) = [string][char]0x2013
    (([string][char]0x00E2) + [char]0x20AC + [char]0x201D) = [string][char]0x2014
    (([string][char]0x00E2) + [char]0x20AC + [char]0x00A6) = [string][char]0x2026
'No se pudo identificar la version del CV'='No se pudo identificar la versión del CV'; 'Recarga el CV antes'='Recargá el CV antes'; 'Actualiza el listado antes'='Actualizá el listado antes'; 'Actualiza el CV antes'='Actualizá el CV antes'; 'Verifica que el servicio de Postulaciones este ejecutandose y revisa la consola del backend'='Verificá que el servicio de Postulaciones esté ejecutándose y revisá la consola del backend'; 'La oferta ya no esta publicada.'='La oferta ya no está publicada.'; 'La oferta vencio y ya no acepta postulaciones.'='La oferta venció y ya no acepta postulaciones.'; 'Token invalido.'='Token inválido.'; 'Notificacion no encontrada.'='Notificación no encontrada.'; 'Notificacion marcada como leida.'='Notificación marcada como leída.'; 'Todas las notificaciones fueron marcadas como leidas.'='Todas las notificaciones fueron marcadas como leídas.'; 'Notificacion recibida.'='Notificación recibida.'; 'Preparacion no encontrada.'='Preparación no encontrada.'; 'La preparacion cambio de estado.'='La preparación cambió de estado.'; 'La integracion del preparador IA no esta habilitada.'='La integración del preparador IA no está habilitada.'; 'El modo, la configuracion o el cupo cambio antes del envio.'='El modo, la configuración o el cupo cambió antes del envío.'
}
foreach ($archivo in (git ls-files -- src)) {
    if ($archivo -notmatch '\.(jsx?|tsx?|cs)$' -or $archivo -match '/(Migrations|obj|bin)/') { continue }
    $contenido = Get-Target $archivo
    $nuevo = $contenido
    foreach ($clave in $mapa.Keys) { $nuevo = $nuevo.Replace($clave, $mapa[$clave]) }
    if ($nuevo -ne $contenido) { $pendientes[$archivo] = $nuevo }
    elseif ($original.ContainsKey($archivo)) {
        $antes = [Text.Encoding]::UTF8.GetString($original[$archivo].Bytes).TrimStart([char]0xFEFF).Replace("`r`n", "`n").Replace("`r", "`n")
        if ($contenido -eq $antes) { $pendientes.Remove($archivo); $original.Remove($archivo) }
    }
}
Write-Targets
