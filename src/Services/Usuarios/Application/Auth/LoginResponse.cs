using Domain.Enums;

namespace Application.Auth;

public record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc
)
{
    public string? RefreshToken { get; init; }
    public DateTime? RefreshExpiresAtUtc { get; init; }
}
