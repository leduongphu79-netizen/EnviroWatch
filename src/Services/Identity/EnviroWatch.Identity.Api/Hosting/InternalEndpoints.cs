using System.Security.Cryptography;
using System.Text;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>Thân request introspect. Key đi trong THÂN (không header, không query) để không vào log truy cập.</summary>
public sealed record IntrospectApiKeyRequest(string? Key);

/// <summary>
/// Endpoint NỘI BỘ cho Gateway kiểm API key (docs/gateway-design.md §8.2, phương án (i) của design Identity §2.2). Ba lớp chặn người ngoài:
/// (1) nằm ở GỐC, NGOÀI <c>/api/v1</c> — route Gateway chỉ ánh xạ vào <c>/api/v1/...</c> (validator bảng route có test), nên kể cả catch-all lỡ
/// thêm lại cũng không tới đây; (2) không có route công khai ở Gateway (allowlist, có test 404); (3) header <c>X-Internal-Key</c> so bằng
/// <see cref="CryptographicOperations.FixedTimeEquals"/> trên SHA-256 (độ dài bằng nhau, không lộ độ dài). Production: không publish cổng 5001.
/// </summary>
/// <remarks>
/// Phản hồi theo tinh thần RFC 7662: hợp lệ → <c>active: true</c> + định danh công khai; MỌI lý do không hợp lệ (sai định dạng, không có, thu
/// hồi, sai secret, chủ key bị vô hiệu hóa / hạ vai trò) → đúng một thân <c>{"active":false}</c>. Logic kiểm là
/// <see cref="ApiKeyService.VerifyAsync"/> đã có test từ Phase 1.
/// </remarks>
public static class InternalEndpoints
{
    public const string IntrospectPath = "/internal/api-keys/introspect";
    public const string KeyHeader = "X-Internal-Key";
    public const int MaxBodyBytes = 1024;

    private sealed class Marker;

    public static IEndpointRouteBuilder MapInternalEndpoints(this IEndpointRouteBuilder app, InternalApiOptions options)
    {
        // Băm một lần lúc map: mỗi request chỉ băm giá trị client gửi rồi so hai mảng 32 byte.
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(options.ApiKey.Trim()));

        app.MapPost(IntrospectPath, async (HttpContext ctx, ApiKeyService keys, ILogger<Marker> log) =>
        {
            NoStore.Apply(ctx.Response);
            var presented = ctx.Request.Headers[KeyHeader];
            if (presented.Count != 1
                || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented[0] ?? string.Empty)), expected))
            {
                // Không đọc thân, không tra DB. Không log giá trị header.
                log.LogWarning("Internal introspection refused: missing or invalid internal key");
                return Results.Json(
                    new
                    {
                        type = "https://envirowatch.local/problems/internal-unauthorized",
                        title = "Unauthorized",
                        status = StatusCodes.Status401Unauthorized,
                        detail = "A valid internal key is required.",
                        traceId = ctx.TraceIdentifier,
                    },
                    contentType: "application/problem+json",
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (ctx.Request.ContentLength is > MaxBodyBytes
                || await JsonBody.ReadAsync<IntrospectApiKeyRequest>(ctx.Request, ctx.RequestAborted) is not { } body
                || body.Key is null
                || body.Key.Length > MaxBodyBytes)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var key = await keys.VerifyAsync(body.Key, ctx.RequestAborted);
            var prefix = ApiKeyFormat.TryParse(body.Key, out var keyId, out _) ? ApiKeyFormat.DisplayPrefix(keyId) : "malformed";
            log.LogInformation("API key introspection {Result} for {KeyPrefix}", key is null ? "inactive" : "active", prefix);

            return key is null
                ? Results.Ok(new { active = false })
                : Results.Ok(new { active = true, apiKeyId = key.Id, keyId = key.KeyId, userId = key.UserId, scopes = key.Scopes });
        }).AllowAnonymous();

        return app;
    }
}
