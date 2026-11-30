using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using EmpleosYpostulaciones.Infrastructure;

namespace Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130002500_NotificacionCupoPersistente")]
public sealed class NotificacionCupoPersistente : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
CREATE FUNCTION encolar_cupo_agente(p_usuario uuid) RETURNS void LANGUAGE plpgsql AS $$
DECLARE
    v_limite integer;
    v_zona text;
    v_inicio timestamp with time zone;
    v_fin timestamp with time zone;
    v_dia timestamp without time zone;
    v_consumidas integer;
    v_clave text;
BEGIN
    SELECT c."LimiteDiario", c."ZonaHoraria" INTO v_limite, v_zona
    FROM configuraciones_postulacion c
    WHERE c."UsuarioId" = p_usuario AND c."Modo" IN ('Automatica', 'Asistida');
    IF NOT FOUND OR v_limite NOT BETWEEN 1 AND 15 THEN RETURN; END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = v_zona) THEN RETURN; END IF;
    v_dia := date_trunc('day', CURRENT_TIMESTAMP AT TIME ZONE v_zona);
    v_inicio := v_dia AT TIME ZONE v_zona;
    v_fin := (v_dia + interval '1 day') AT TIME ZONE v_zona;
    SELECT count(*) INTO v_consumidas FROM preparaciones_postulacion p
    WHERE p."UsuarioId" = p_usuario AND p."Origen" = 'IniciativaIA'
      AND p."ContabilizadaEnCupo" = TRUE
      AND p."Estado" NOT IN ('Cancelada', 'CancelacionSolicitada', 'Fallida')
      AND p."FechaContabilizacionUtc" >= v_inicio AND p."FechaContabilizacionUtc" < v_fin;
    IF v_consumidas < v_limite THEN RETURN; END IF;
    -- Misma clave que NotificacionesPostulaciones.CupoDiarioAsync.
    v_clave := to_char(v_inicio AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS') || ':' || v_limite::text;
    INSERT INTO bandeja_eventos_notificacion(usuario_id, evento, clave_evento, contenido)
    VALUES (p_usuario, 'N14', v_clave, jsonb_build_object(
      'usuarioId', p_usuario, 'evento', 'N14', 'claveEvento', v_clave,
      'mensaje', format('Alcanzaste el límite diario de %s postulaciones del agente. Las postulaciones automáticas se reanudarán cuando haya cupo disponible.', v_limite),
      'conversacionId', NULL, 'tipo', 3))
    ON CONFLICT (usuario_id, evento, clave_evento) DO NOTHING;
END;
$$;

CREATE FUNCTION comprobar_cupo_agente_trigger() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    PERFORM encolar_cupo_agente(NEW."UsuarioId");
    RETURN NEW;
END;
$$;

-- Ejecutar al confirmar la transacción: se cuenta el estado final, no un borrador intermedio.
CREATE CONSTRAINT TRIGGER cupo_agente_preparacion_insert
AFTER INSERT ON preparaciones_postulacion DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW WHEN (NEW."ContabilizadaEnCupo") EXECUTE FUNCTION comprobar_cupo_agente_trigger();

CREATE CONSTRAINT TRIGGER cupo_agente_preparacion_update
AFTER UPDATE ON preparaciones_postulacion DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW WHEN (NEW."ContabilizadaEnCupo" AND (
    OLD."ContabilizadaEnCupo" IS DISTINCT FROM NEW."ContabilizadaEnCupo" OR
    OLD."Estado" IS DISTINCT FROM NEW."Estado" OR
    OLD."FechaContabilizacionUtc" IS DISTINCT FROM NEW."FechaContabilizacionUtc"))
EXECUTE FUNCTION comprobar_cupo_agente_trigger();

CREATE CONSTRAINT TRIGGER cupo_agente_config_insert
AFTER INSERT ON configuraciones_postulacion DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW EXECUTE FUNCTION comprobar_cupo_agente_trigger();

CREATE CONSTRAINT TRIGGER cupo_agente_config_update
AFTER UPDATE ON configuraciones_postulacion DEFERRABLE INITIALLY DEFERRED
FOR EACH ROW WHEN (OLD."Modo" IS DISTINCT FROM NEW."Modo" OR
    OLD."LimiteDiario" IS DISTINCT FROM NEW."LimiteDiario" OR
    OLD."ZonaHoraria" IS DISTINCT FROM NEW."ZonaHoraria")
EXECUTE FUNCTION comprobar_cupo_agente_trigger();

-- Recuperar el aviso de las cuentas que YA alcanzaron su límite hoy.
DO $$ DECLARE u uuid; BEGIN
    FOR u IN SELECT "UsuarioId" FROM configuraciones_postulacion WHERE "Modo" IN ('Automatica','Asistida') LOOP
        PERFORM encolar_cupo_agente(u);
    END LOOP;
END; $$;
-- Reintentar inmediatamente los N14 pendientes, sin tocar los ya entregados.
UPDATE bandeja_eventos_notificacion SET siguiente_utc = now()
WHERE evento = 'N14' AND siguiente_utc <> 'infinity'::timestamptz;
""");

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
DROP TRIGGER IF EXISTS cupo_agente_preparacion_insert ON preparaciones_postulacion;
DROP TRIGGER IF EXISTS cupo_agente_preparacion_update ON preparaciones_postulacion;
DROP TRIGGER IF EXISTS cupo_agente_config_insert ON configuraciones_postulacion;
DROP TRIGGER IF EXISTS cupo_agente_config_update ON configuraciones_postulacion;
DROP FUNCTION IF EXISTS comprobar_cupo_agente_trigger();
DROP FUNCTION IF EXISTS encolar_cupo_agente(uuid);
""");
}
