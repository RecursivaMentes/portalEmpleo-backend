using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using EmpleosYpostulaciones.Infrastructure;

namespace Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261129231600_BandejaEventos")]
public sealed class BandejaEventos : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
CREATE TABLE bandeja_eventos_notificacion (
    usuario_id uuid NOT NULL,
    evento text NOT NULL,
    clave_evento text NOT NULL,
    contenido jsonb NOT NULL,
    intentos integer NOT NULL DEFAULT 0,
    creada_utc timestamp with time zone NOT NULL DEFAULT now(),
    siguiente_utc timestamp with time zone NOT NULL DEFAULT now(),
    PRIMARY KEY (usuario_id, evento, clave_evento)
);
CREATE INDEX ix_bandeja_eventos_siguiente ON bandeja_eventos_notificacion (siguiente_utc, creada_utc);
""");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE bandeja_eventos_notificacion;");
}
