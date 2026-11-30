using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Usuarios.Infrastructure;

namespace Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129231500_TiempoRealCambios")]
public sealed class TiempoRealCambios : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
CREATE FUNCTION recursiva_notificar_cambios_usuarios() RETURNS trigger LANGUAGE plpgsql AS $fn$
BEGIN
    IF TG_OP = 'DELETE' THEN
        PERFORM pg_notify('recursiva_actualizaciones', OLD."UsuarioId"::text);
        RETURN OLD;
    END IF;
    PERFORM pg_notify('recursiva_actualizaciones', NEW."UsuarioId"::text);
    IF TG_OP = 'UPDATE' AND OLD."UsuarioId" IS DISTINCT FROM NEW."UsuarioId" THEN
        PERFORM pg_notify('recursiva_actualizaciones', OLD."UsuarioId"::text);
    END IF;
    RETURN NEW;
END;
$fn$;
CREATE TRIGGER recursiva_cambio AFTER INSERT OR UPDATE OR DELETE ON notificaciones FOR EACH ROW EXECUTE FUNCTION recursiva_notificar_cambios_usuarios();
""");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
DROP TRIGGER IF EXISTS recursiva_cambio ON notificaciones;
DROP FUNCTION IF EXISTS recursiva_notificar_cambios_usuarios();
""");
}
