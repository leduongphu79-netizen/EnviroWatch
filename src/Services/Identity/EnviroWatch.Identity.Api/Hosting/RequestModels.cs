namespace EnviroWatch.Identity.Api.Hosting;

// Thân request. CHỈ có các trường được phép: không record nào có Role / Status / UserId, nên client không gửi được (bị bỏ qua).

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RefreshRequest(string? RefreshToken);

public sealed record UpdateProfileRequest(string? DisplayName);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <param name="Rules">Thiếu / null = mọi luật.</param>
public sealed record SubscriptionRequest(string? MinSeverity, string?[]? Rules, bool? Enabled);

public sealed record DisableUserRequest(string? Reason);

public sealed record SetRoleRequest(string? Role);

public sealed record CreateApiKeyRequest(string? Name);
