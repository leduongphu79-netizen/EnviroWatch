using System.Globalization;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Admin;
using Microsoft.Extensions.Primitives;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary><c>/admin/*</c> — policy <see cref="IdentityPolicies.Admin"/> trên group; vai trò lấy từ DB (design §6.3).</summary>
public static class AdminEndpoints
{
    private const int DefaultPageSize = 50;

    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder admin)
    {
        admin.MapGet("/users", async (HttpContext ctx, AdminService service) =>
        {
            var query = ParseQuery(ctx.Request.Query);
            if (query is null)
            {
                return ProblemResults.For(IdentityError.InvalidQuery, ctx);
            }

            return Results.Ok(PageDto.Create(await service.ListUsersAsync(query, ctx.RequestAborted)));
        });

        admin.MapPost("/users/{id}/disable", async (string id, HttpContext ctx, AdminService service) =>
        {
            // Thân không bắt buộc (chỉ có lý do); thân có mà hỏng thì vẫn là lỗi.
            DisableUserRequest? body = null;
            if (ctx.Request.ContentLength is > 0 || ctx.Request.Headers.TransferEncoding.Count > 0)
            {
                body = await JsonBody.ReadAsync<DisableUserRequest>(ctx.Request, ctx.RequestAborted);
                if (body is null)
                {
                    return ProblemResults.For(IdentityError.InvalidBody, ctx);
                }
            }

            if (!Guid.TryParseExact(id, "D", out var targetId))
            {
                return ProblemResults.For(IdentityError.UserNotFound, ctx);
            }

            var result = await service.DisableAsync(CurrentUser.Get(ctx).Id, targetId, body?.Reason, ctx.RequestAborted);
            return result.Ok ? Results.Ok(AdminUserDto.Create(result.Value!)) : ProblemResults.For(result, ctx);
        });

        admin.MapPost("/users/{id}/enable", async (string id, HttpContext ctx, AdminService service) =>
        {
            if (!Guid.TryParseExact(id, "D", out var targetId))
            {
                return ProblemResults.For(IdentityError.UserNotFound, ctx);
            }

            var result = await service.EnableAsync(CurrentUser.Get(ctx).Id, targetId, ctx.RequestAborted);
            return result.Ok ? Results.Ok(AdminUserDto.Create(result.Value!)) : ProblemResults.For(result, ctx);
        });

        // Tầng 2: vai trò developer (design §2.2).
        admin.MapPut("/users/{id}/role", async (string id, HttpContext ctx, AdminService service) =>
        {
            var body = await JsonBody.ReadAsync<SetRoleRequest>(ctx.Request, ctx.RequestAborted);
            if (body is null)
            {
                return ProblemResults.For(IdentityError.InvalidBody, ctx);
            }

            if (!Guid.TryParseExact(id, "D", out var targetId))
            {
                return ProblemResults.For(IdentityError.UserNotFound, ctx);
            }

            var result = await service.SetRoleAsync(CurrentUser.Get(ctx).Id, targetId, body.Role, ctx.RequestAborted);
            return result.Ok ? Results.Ok(AdminUserDto.Create(result.Value!)) : ProblemResults.For(result, ctx);
        });

        return admin;
    }

    /// <summary>Mỗi tham số tối đa một lần; giá trị ngoài miền → <c>null</c> (400).</summary>
    private static UserQuery? ParseQuery(IQueryCollection q)
    {
        if (!TrySingle(q["page"], out var pageRaw) || !TrySingle(q["pageSize"], out var sizeRaw)
            || !TrySingle(q["role"], out var role) || !TrySingle(q["status"], out var status))
        {
            return null;
        }

        var page = 1;
        if (pageRaw is not null && (!int.TryParse(pageRaw, NumberStyles.None, CultureInfo.InvariantCulture, out page) || page < 1))
        {
            return null;
        }

        var size = DefaultPageSize;
        if (sizeRaw is not null && (!int.TryParse(sizeRaw, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size is < 1 or > AdminService.MaxPageSize))
        {
            return null;
        }

        if ((role is not null && !Roles.IsValid(role)) || (status is not null && !AccountStatus.IsValid(status)))
        {
            return null;
        }

        return new UserQuery(page, size, role, status);
    }

    private static bool TrySingle(StringValues values, out string? value)
    {
        value = values.Count == 1 ? values[0] : null;
        return values.Count <= 1;
    }
}
