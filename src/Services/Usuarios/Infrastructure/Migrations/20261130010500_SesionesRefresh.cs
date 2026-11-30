using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Usuarios.Infrastructure;

namespace Infrastructure.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130010500_SesionesRefresh")]
public sealed class SesionesRefreshMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE sesiones_refresh (
            hash_token varchar(64) PRIMARY KEY,
            familia uuid NOT NULL,
            usuario_id uuid NOT NULL REFERENCES usuarios("Id") ON DELETE CASCADE,
            huella_clave varchar(64) NOT NULL,
            vence_utc timestamptz NOT NULL,
            usado_utc timestamptz NULL,
            revocada boolean NOT NULL DEFAULT false
        );
        CREATE INDEX ix_sesiones_refresh_familia ON sesiones_refresh(familia);
        CREATE INDEX ix_sesiones_refresh_vence ON sesiones_refresh(vence_utc);
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE sesiones_refresh;");
}
