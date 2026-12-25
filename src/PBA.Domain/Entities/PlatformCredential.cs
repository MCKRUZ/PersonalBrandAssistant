namespace PBA.Domain.Entities;

using PBA.Domain.Enums;

public class PlatformCredential
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Platform Platform { get; init; }

    // Publishing (default, preserves the meaning of every existing row) vs Analytics. Lets one active
    // Publishing token and one active Analytics token coexist per platform.
    public CredentialPurpose Purpose { get; init; } = CredentialPurpose.Publishing;
    public string EncryptedAccessToken { get; set; } = string.Empty;
    public string? EncryptedRefreshToken { get; set; }
    public DateTimeOffset? AccessTokenExpiresAt { get; set; }
    public DateTimeOffset? RefreshTokenExpiresAt { get; set; }
    public string? Scopes { get; set; }
    public bool IsActive { get; set; }

    // When the provider first refused to refresh this token (revoked on the provider's own page, expired,
    // or unreadable). Null while the token still refreshes. Cleared by a successful refresh or a new consent.
    // For YouTube it starts the clock on deleting the data stored under that consent (Developer Policies III.D.2).
    public DateTimeOffset? RefreshFailedSince { get; set; }
    public string? EncryptedCookies { get; set; }
    public string? EncryptedIntegrationToken { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
