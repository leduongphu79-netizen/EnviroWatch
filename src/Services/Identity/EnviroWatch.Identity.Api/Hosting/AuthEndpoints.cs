using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Security;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary><c>/auth/*</c> — ẩn danh (design §2.1).</summary>
public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder v1)
    {
        var auth = v1.MapGroup("/auth").AllowAnonymous();

        auth.MapPost("/register", async (HttpContext ctx, AccountService accounts) =>
        {
            var body = await JsonBody.ReadAsync<RegisterRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await accounts.RegisterAsync(body.Email, body.Password, body.DisplayName, ctx.RequestAborted);

            // Không có header Location: đường dẫn nội bộ /api/v1/me khác URL công khai /api/identity/me.
            return result.Ok ? Results.Json(ProfileDto.Create(result.Value!), statusCode: StatusCodes.Status201Created) : ProblemResults.For(result, ctx);
        }).RequireRateLimiting(IdentityPolicies.PasswordHashing);

        auth.MapPost("/login", async (HttpContext ctx, AccountService accounts, ITokenIssuer tokens) =>
        {
            var body = await JsonBody.ReadAsync<LoginRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await accounts.LoginAsync(body.Email, body.Password, ctx.RequestAborted);
            return TokenResult(result, tokens, ctx);
        }).RequireRateLimiting(IdentityPolicies.PasswordHashing);

        auth.MapPost("/refresh", async (HttpContext ctx, AccountService accounts, ITokenIssuer tokens) =>
        {
            var body = await JsonBody.ReadAsync<RefreshRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await accounts.RefreshAsync(body.RefreshToken, ctx.RequestAborted);
            return TokenResult(result, tokens, ctx);
        });

        // Luôn 204, kể cả thân sai hay token rác: không cho biết token có hợp lệ hay không.
        auth.MapPost("/logout", async (HttpContext ctx, AccountService accounts) =>
        {
            var body = await JsonBody.ReadAsync<RefreshRequest>(ctx.Request, ctx.RequestAborted);
            await accounts.LogoutAsync(body?.RefreshToken, ctx.RequestAborted);
            return Results.NoContent();
        });

        return v1;
    }

    /// <summary>Phản hồi có token: không cho lưu đệm (<see cref="NoStore"/>).</summary>
    private static IResult TokenResult(Result<SessionResult> result, ITokenIssuer tokens, HttpContext ctx)
    {
        if (!result.Ok)
        {
            return ProblemResults.For(result, ctx);
        }

        NoStore.Apply(ctx.Response);
        return Results.Ok(TokenResponse.Create(result.Value!, tokens.AccessTokenLifetime));
    }
}
