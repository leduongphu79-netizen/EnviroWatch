using System.Globalization;
using System.Text.Json;
using EnviroWatch.Notification.Worker.Domain.Inbox;
using EnviroWatch.Notification.Worker.Hosting.Security;
using Microsoft.AspNetCore.Http.HttpResults;

namespace EnviroWatch.Notification.Worker.Hosting;

/// <summary>
/// Bốn endpoint đọc thông báo (design §1). IDOR bằng cấu trúc (§5.5): người dùng chỉ đến từ claim <c>sub</c> của token đã kiểm, không handler nào đọc user id từ đường dẫn, query hay thân.
/// </summary>
public static class InboxEndpoints
{
    /// <summary>Thân lớn nhất hợp lệ chỉ là <c>{"upTo":"&lt;guid&gt;"}</c>. Cùng giá trị với giới hạn Kestrel trong Program.cs.</summary>
    public const int MaxBodyBytes = 4096;

    public static RouteGroupBuilder MapInboxEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/notifications", ListAsync);
        group.MapGet("/notifications/unread-count", UnreadCountAsync);
        group.MapPost("/notifications/read-all", ReadAllAsync);
        group.MapPost("/notifications/{id}/read", ReadAsync);
        return group;
    }

    private static async Task<IResult> ListAsync(HttpContext ctx, InboxService inbox, CancellationToken ct)
    {
        var query = ctx.Request.Query;

        var limit = InboxService.DefaultLimit;
        if (query.TryGetValue("limit", out var limitValue)
            && (limitValue.Count != 1
                || !int.TryParse(limitValue[0], NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                || limit is < 1 or > InboxService.MaxLimit))
        {
            return ProblemResults.InvalidLimit(ctx);
        }

        var unreadOnly = false;
        if (query.TryGetValue("unread", out var unreadValue))
        {
            if (unreadValue.Count == 1 && unreadValue[0] is "true")
            {
                unreadOnly = true;
            }
            else if (unreadValue.Count != 1 || unreadValue[0] is not "false")
            {
                return ProblemResults.InvalidUnread(ctx);
            }
        }

        InboxCursor? after = null;
        if (query.TryGetValue("cursor", out var cursorValue))
        {
            if (cursorValue.Count != 1 || !InboxCursor.TryParse(cursorValue[0], out var parsed))
            {
                return ProblemResults.InvalidCursor(ctx);
            }

            after = parsed;
        }

        var page = await inbox.ListAsync(CurrentUser.Id(ctx), unreadOnly, after, limit, ct);
        return TypedResults.Ok(NotificationListResponse.From(page));
    }

    private static async Task<Ok<UnreadCountResponse>> UnreadCountAsync(HttpContext ctx, InboxService inbox, CancellationToken ct)
    {
        var count = await inbox.CountUnreadAsync(CurrentUser.Id(ctx), ct);
        return TypedResults.Ok(new UnreadCountResponse(count.Unread, count.Capped));
    }

    private static async Task<IResult> ReadAsync(string id, HttpContext ctx, InboxService inbox, CancellationToken ct)
    {
        if (!TryParseId(id, out var notificationId))
        {
            return ProblemResults.NotificationNotFound(ctx);
        }

        var item = await inbox.MarkReadAsync(CurrentUser.Id(ctx), notificationId, ct);
        return item is null ? ProblemResults.NotificationNotFound(ctx) : TypedResults.Ok(NotificationResponse.From(item));
    }

    private static async Task<IResult> ReadAllAsync(HttpContext ctx, InboxService inbox, CancellationToken ct)
    {
        var (body, tooLarge) = await ReadBodyAsync(ctx.Request, ct);
        if (tooLarge)
        {
            return ProblemResults.PayloadTooLarge(ctx);
        }

        if (!ctx.Request.HasJsonContentType() || !TryReadUpTo(body!, out var upToText))
        {
            return ProblemResults.InvalidRequest(ctx);
        }

        if (!TryParseId(upToText, out var upTo))
        {
            return ProblemResults.NotificationNotFound(ctx);
        }

        var marked = await inbox.MarkAllReadAsync(CurrentUser.Id(ctx), upTo, ct);
        return marked is { } count ? TypedResults.Ok(new MarkAllReadResponse(count)) : ProblemResults.NotificationNotFound(ctx);
    }

    /// <summary>Chỉ dạng chuẩn có gạch nối mà API trả ra; mọi dạng khác coi như không tồn tại.</summary>
    private static bool TryParseId(string text, out Guid id) => Guid.TryParseExact(text, "D", out id);

    private static bool TryReadUpTo(byte[] body, out string upTo)
    {
        upTo = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("upTo", out var element)
                || element.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            upTo = element.GetString()!;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Đọc có trần: kiểm Content-Length trước, rồi đếm khi đọc (thân chunked không có Content-Length). Kestrel cũng chặn ở cùng giá trị và báo bằng ngoại lệ.</summary>
    private static async Task<(byte[]? Body, bool TooLarge)> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return (null, true);
        }

        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[1024];
            int read;
            while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxBodyBytes)
                {
                    return (null, true);
                }
            }

            return (buffer.ToArray(), false);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, true);
        }
    }
}

/// <summary>Người dùng hiện tại, CHỈ từ token đã kiểm. <see cref="JwtSetup.HasRequiredClaims"/> đã bảo đảm <c>sub</c> là Guid.</summary>
public static class CurrentUser
{
    public static Guid Id(HttpContext ctx) => Guid.Parse(ctx.User.FindFirst(JwtClaims.Subject)!.Value);
}
