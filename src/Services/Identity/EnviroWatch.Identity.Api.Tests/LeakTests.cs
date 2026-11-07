using System.Net;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Npgsql;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// Rò rỉ dữ liệu (design §11): log không chứa mật khẩu / hash / token / khóa / email đầy đủ; lỗi 500 không lộ nội bộ; 400 không phản
/// chiếu input. Log ghi ở mức Trace qua toàn bộ host (cả ASP.NET Core và JwtBearer), như LogLeakTests của Notification.
/// </summary>
public class LeakTests
{
    [Fact]
    public async Task Logs_of_a_full_session_contain_no_secrets_and_no_full_email()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = new IdentityApiFactory(logs: logs);
        var api = new ApiClient(factory.CreateClient());
        var email = TestData.Email("leaky.person");
        const string wrongPassword = "this is the wrong one";

        await api.RegisterOkAsync(email);
        await api.RegisterAsync(email); // trùng
        await api.LoginAsync(email, wrongPassword);
        await api.LoginAsync("nobody.here@" + TestData.Domain, wrongPassword);
        var login = await ApiClient.JsonAsync(await api.LoginAsync(email));
        var access = login.GetProperty("accessToken").GetString()!;
        var refresh = login.GetProperty("refreshToken").GetString()!;

        await api.GetAsync("/api/v1/me", access);
        await api.GetAsync("/api/v1/me", access + "x"); // chữ ký hỏng
        await api.GetAsync("/api/v1/me", TokenForge.Sign(TestData.NewSigningKey(), new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["tv"] = 0 }, TestData.Now, TimeSpan.FromMinutes(5)));
        await api.PutJsonAsync("/api/v1/me/subscriptions/hanoi", new { }, access);
        var rotated = await ApiClient.JsonAsync(await api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh }));
        await api.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = refresh }); // dùng lại → Warning
        await api.PostJsonAsync("/api/v1/me/password", new { currentPassword = wrongPassword, newPassword = TestData.OtherPassword }, access);
        await api.PostJsonAsync("/api/v1/me/password", new { currentPassword = TestData.Password, newPassword = TestData.OtherPassword }, access);
        factory.Time.Advance(TimeSpan.FromHours(1));
        await api.GetAsync("/api/v1/me", access); // hết hạn

        var hash = (await factory.Store.FindByEmailAsync(email, default))!.PasswordHash;
        var text = logs.AllText;

        // Đối chứng: log thật sự được ghi, và có email ĐÃ CHE.
        Assert.Contains("Login failed (bad-password) for l***@" + TestData.Domain, text);
        Assert.Contains("Refresh token reuse detected", text);
        Assert.True(logs.Entries.Count > 20);

        var forbidden = new[]
        {
            email, "nobody.here@" + TestData.Domain, TestData.Password, TestData.OtherPassword, wrongPassword,
            hash, hash[..29], access, access.Split('.')[2], refresh, refresh[4..], rotated.GetProperty("refreshToken").GetString()!,
            factory.SigningKey,
        };
        foreach (var secret in forbidden)
        {
            Assert.DoesNotContain(secret, text);
        }

        Assert.DoesNotContain("$2a$", text);
        Assert.DoesNotContain("$2b$", text);
    }

    [Fact]
    public async Task Unhandled_database_error_returns_a_bare_500()
    {
        var store = new InMemoryIdentityStore();
        using var factory = new IdentityApiFactory(store: store, stores: (new ThrowingUserStore(), store, store, store));
        var api = new ApiClient(factory.CreateClient());

        var response = await api.LoginAsync("someone@" + TestData.Domain);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var json = await ApiClient.JsonAsync(response);
        Assert.Equal(["type", "title", "status", "traceId"], json.EnumerateObject().Select(p => p.Name));
        foreach (var leak in new[] { "Npgsql", "Host=", "Password", "hunter2", "users", " at ", "someone@" })
        {
            Assert.DoesNotContain(leak, body);
        }
    }

    [Fact]
    public async Task Error_details_never_echo_client_input()
    {
        using var factory = new IdentityApiFactory();
        var api = new ApiClient(factory.CreateClient());
        const string marker = "<script>alert(1)</script>";

        var responses = new[]
        {
            await api.PostJsonAsync("/api/v1/auth/register", new { email = marker + "@x.test", password = TestData.Password, displayName = "X" }),
            // > 128 ký tự để chắc chắn bị từ chối (chính marker 25 ký tự là mật khẩu hợp lệ).
            await api.PostJsonAsync("/api/v1/auth/register", new { email = "ok@x.test", password = marker + new string('x', 120), displayName = "X" }),
            await api.PostJsonAsync("/api/v1/auth/register", new { email = "ok2@x.test", password = TestData.Password, displayName = marker + "\n" }),
            await api.PostJsonAsync("/api/v1/auth/login", new { email = marker, password = marker }),
            await api.PostRawAsync("/api/v1/auth/register", "{\"email\": \"" + marker),
        };

        foreach (var response in responses)
        {
            Assert.True((int)response.StatusCode is >= 400 and < 500);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("script", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/api/v1", body);
        }
    }

    /// <summary>Giả lập Npgsql ném lỗi có chuỗi kết nối trong message (như khi sai cấu hình).</summary>
    private sealed class ThrowingUserStore : IUserStore
    {
        private static Exception Boom() => new NpgsqlException("Failed to connect: Host=postgres;Username=postgres;Password=hunter2 table users");

        public Task<bool> TryCreateAsync(UserAccount user, CancellationToken ct) => throw Boom();
        public Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken ct) => throw Boom();
        public Task<UserAccount?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) => throw Boom();
        public Task<UserAccount?> UpdateDisplayNameAsync(Guid id, string displayName, DateTimeOffset now, CancellationToken ct) => throw Boom();
        public Task<bool> UpdatePasswordHashAsync(Guid id, string passwordHash, bool bumpTokenVersion, DateTimeOffset now, CancellationToken ct) => throw Boom();
        public Task<UserAccount?> SetStatusAsync(Guid id, string status, Guid? changedBy, string? reason, DateTimeOffset now, CancellationToken ct) => throw Boom();
        public Task<UserAccount?> SetRoleAsync(Guid id, string role, DateTimeOffset now, CancellationToken ct) => throw Boom();
        public Task<bool> BumpTokenVersionAsync(Guid id, DateTimeOffset now, CancellationToken ct) => throw Boom();
        public Task<UserPage> ListAsync(UserQuery query, CancellationToken ct) => throw Boom();
    }
}
