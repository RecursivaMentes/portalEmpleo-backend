using Domain.Entities;
namespace Application.Auth;

public sealed record RenovacionRefresh(LoginResponse? Sesion, bool EnCurso = false);

public interface ISesionesRefresh
{
    Task<(string Token, DateTime Vencimiento)> CrearAsync(Usuario usuario, CancellationToken ct);
    Task<RenovacionRefresh> RenovarAsync(string token, CancellationToken ct);
    Task RevocarAsync(string token, CancellationToken ct);
}
