using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.ApiKeys;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// <c>/me/api-keys</c> — Tầng 2, policy <see cref="IdentityPolicies.Developer"/> (developer hoặc admin). User id luôn từ token; Id key
/// trong URL chỉ được tra trong phạm vi key của chính người gọi, nên key của người khác là 404 như key không tồn tại (design §7.5).
/// </summary>
public static class ApiKeyEndpoints
{
    public static RouteGroupBuilder MapApiKeyEndpoints(this RouteGroupBuilder keys)
    {
        keys.MapPost("", async (HttpContext ctx, ApiKeyService service) =>
        {
            var body = await JsonBody.ReadAsync<CreateApiKeyRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await service.CreateAsync(CurrentUser.Get(ctx).Id, body.Name, ctx.RequestAborted);
            if (!result.Ok)
            {
                return ProblemResults.For(result, ctx);
            }

            // Phản hồi chứa bí mật: không cho proxy / trình duyệt lưu đệm.
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(CreatedApiKeyDto.Create(result.Value!), statusCode: StatusCodes.Status201Created);
        });

        keys.MapGet("", async (HttpContext ctx, ApiKeyService service) =>
        {
            var list = await service.ListAsync(CurrentUser.Get(ctx).Id, ctx.RequestAborted);
            return Results.Ok(list.Select(ApiKeyDto.Create).ToArray());
        });

        keys.MapDelete("/{id}", async (string id, HttpContext ctx, ApiKeyService service) =>
        {
            if (!Guid.TryParseExact(id, "D", out var keyId))
            {
                return ProblemResults.For(IdentityError.ApiKeyNotFound, ctx);
            }

            var error = await service.RevokeAsync(CurrentUser.Get(ctx).Id, keyId, ctx.RequestAborted);
            return error == IdentityError.None ? Results.NoContent() : ProblemResults.For(error, ctx);
        });

        return keys;
    }
}
