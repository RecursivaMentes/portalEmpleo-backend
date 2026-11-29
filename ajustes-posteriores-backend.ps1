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


$old = @'
var minutos = Math.Clamp(configuracion.GetValue<int?>("PostulacionesIA:IntervaloMinutos") ?? 1, 1, 60);
'@
$new = @'
const int minutos = 1;
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Api/Services/ProgramadorPostulaciones.cs' $old $new 1

$old = @'
var segundos = Math.Clamp(configuracion.GetValue<int?>("PostulacionesIA:IntervaloSegundos") ?? minutos * 60, 10, 3600);
'@
$new = @'
const int segundos = 60;
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Api/Services/ProgramadorPostulaciones.cs' $old $new 1

$path = 'src/Services/EmpleosYpostulaciones/Api/Endpoints/PendientesYPreparacionesEndpoints.cs'
$texto = Get-Target $path
$patron = 'intervaloSegundos = Math\.Clamp\(configuracion\.GetValue<int\?>\("PostulacionesIA:IntervaloSegundos"\) \?\?\s*Math\.Clamp\(configuracion\.GetValue<int\?>\("PostulacionesIA:IntervaloMinutos"\) \?\? 1, 1, 60\) \* 60, 10, 3600\),\s*intervaloMinutos = Math\.Clamp\(configuracion\.GetValue<int\?>\("PostulacionesIA:IntervaloMinutos"\) \?\? 1, 1, 60\),'
if ([regex]::Matches($texto,$patron).Count -ne 1) { throw 'No se encontro el intervalo del endpoint.' }
$pendientes[$path] = [regex]::Replace($texto,$patron,"intervaloSegundos = 60,`n                 intervaloMinutos = 1,")

$old = @'
ClaimsPrincipal usuario, HttpRequest req,
            IConfiguracionOperativaPostulaciones repo, CancellationToken ct) =>
'@
$new = @'
ClaimsPrincipal usuario, HttpRequest req,
            IConfiguracionOperativaPostulaciones repo, IRegistroProcesamientoAutonomo registro,
            NotificacionesPostulaciones notificaciones, CancellationToken ct) =>
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Api/Endpoints/ConfiguracionInternaEndpoints.cs' $old $new 1

$old = @'
            await repo.GuardarAsync(usuarioId, solicitud, operacionId, ct);
'@
$new = @'
            await repo.GuardarAsync(usuarioId, solicitud, operacionId, ct);
            try
            {
                var (inicio, fin) = ProcesamientoAutonomoService.DiaLocalUtc(DateTime.UtcNow, solicitud.ZonaHoraria);
                if (await registro.CupoConsumidoAsync(usuarioId, inicio, fin, ct) >= solicitud.LimiteDiario)
                    await notificaciones.CupoDiarioAsync(usuarioId, inicio, solicitud.LimiteDiario);
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("No se pudo verificar el cupo: {0}.", ex.GetType().Name); }
'@
Patch-Text 'src/Services/EmpleosYpostulaciones/Api/Endpoints/ConfiguracionInternaEndpoints.cs' $old $new 1

Write-Targets
