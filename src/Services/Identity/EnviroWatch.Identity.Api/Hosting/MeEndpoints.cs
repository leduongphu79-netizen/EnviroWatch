using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Subscriptions;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// <c>/me/*</c> — chỉ dữ liệu của CHÍNH người gọi. User id luôn lấy từ <see cref="CurrentUser"/> (token đã kiểm với DB); URL chỉ mang
/// vùng, không mang id của ai, nên không có IDOR để khai thác (design §7.5).
/// </summary>
public static class MeEndpoints
{
    public static RouteGroupBuilder MapMeEndpoints(this RouteGroupBuilder me)
    {
        me.MapGet("", (HttpContext ctx) => Results.Ok(ProfileDto.Create(CurrentUser.Get(ctx))));

        me.MapPatch("", async (HttpContext ctx, AccountService accounts) =>
        {
            var body = await JsonBody.ReadAsync<UpdateProfileRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await accounts.UpdateDisplayNameAsync(CurrentUser.Get(ctx).Id, body.DisplayName, ctx.RequestAborted);
            return result.Ok ? Results.Ok(ProfileDto.Create(result.Value!)) : ProblemResults.For(result, ctx);
        });

        me.MapPost("/password", async (HttpContext ctx, AccountService accounts) =>
        {
            var body = await JsonBody.ReadAsync<ChangePasswordRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var result = await accounts.ChangePasswordAsync(CurrentUser.Get(ctx).Id, body.CurrentPassword, body.NewPassword, ctx.RequestAborted);
            return result.Ok ? Results.NoContent() : ProblemResults.For(result, ctx);
        }).RequireRateLimiting(IdentityPolicies.PasswordHashing);

        me.MapGet("/subscriptions", async (HttpContext ctx, SubscriptionService subscriptions) =>
        {
            var list = await subscriptions.ListAsync(CurrentUser.Get(ctx).Id, ctx.RequestAborted);
            return Results.Ok(list.Select(SubscriptionDto.Create).ToArray());
        });

        me.MapPut("/subscriptions/{region}", async (string region, HttpContext ctx, SubscriptionService subscriptions) =>
        {
            var body = await JsonBody.ReadAsync<SubscriptionRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            var input = new SubscriptionInput(body.MinSeverity, body.Rules, body.Enabled);
            var result = await subscriptions.UpsertAsync(CurrentUser.Get(ctx).Id, region, input, ctx.RequestAborted);
            if (!result.Ok)
            {
                return ProblemResults.For(result, ctx);
            }

            var dto = SubscriptionDto.Create(result.Value!.Subscription);
            return Results.Json(dto, statusCode: result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        });

        me.MapDelete("/subscriptions/{region}", async (string region, HttpContext ctx, SubscriptionService subscriptions) =>
        {
            var error = await subscriptions.DeleteAsync(CurrentUser.Get(ctx).Id, region, ctx.RequestAborted);
            return error == IdentityError.None ? Results.NoContent() : ProblemResults.For(error, ctx);
        });

        return me;
    }
}
