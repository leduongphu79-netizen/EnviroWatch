using Microsoft.EntityFrameworkCore;

namespace EnviroWatch.Identity.Api.Data;

/// <summary>
/// Tạo schema cho <c>identity_db</c> bằng SQL idempotent (design §3).
/// </summary>
/// <remarks>
/// Không dùng riêng <c>EnsureCreatedAsync()</c>: hàm đó không làm gì nếu database đã có bảng — mà <c>identity_db</c> đã có
/// <c>SchemaMarkers</c> từ Phase 0 (đúng bẫy Alert đã gặp). Không dùng EF migrations: cần <c>dotnet-ef</c>, chưa được phép cài.
/// CHECK được viết đủ ngay từ đầu: <c>CREATE TABLE IF NOT EXISTS</c> không sửa ràng buộc của bảng đã có.
/// </remarks>
public static class IdentityDbBootstrapper
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS users (
          id                uuid        PRIMARY KEY,
          email             text        NOT NULL,
          display_name      text        NOT NULL,
          password_hash     text        NOT NULL,
          role              text        NOT NULL DEFAULT 'user'   CHECK (role IN ('user','developer','admin')),
          status            text        NOT NULL DEFAULT 'active' CHECK (status IN ('active','disabled')),
          token_version     integer     NOT NULL DEFAULT 0,
          version           bigint      NOT NULL DEFAULT 1,
          published_version bigint      NOT NULL DEFAULT 0,
          created_at        timestamptz NOT NULL,
          updated_at        timestamptz NOT NULL,
          disabled_at       timestamptz NULL,
          disabled_by       uuid        NULL,
          disabled_reason   text        NULL,
          CONSTRAINT ux_users_email UNIQUE (email),
          CONSTRAINT ck_users_email_normalized CHECK (email = lower(email) AND length(email) <= 254)
        );

        -- Publisher hỏi mỗi vài giây; index chỉ chứa user đang chờ gửi nên không phải quét cả bảng.
        CREATE INDEX IF NOT EXISTS ix_users_unpublished ON users (id) WHERE published_version < version;

        CREATE TABLE IF NOT EXISTS subscriptions (
          id            uuid        PRIMARY KEY,
          user_id       uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
          region_id     uuid        NOT NULL,
          min_severity  text        NOT NULL DEFAULT 'warning' CHECK (min_severity IN ('warning','critical')),
          rule_ids      uuid[]      NULL,
          enabled       boolean     NOT NULL DEFAULT true,
          created_at    timestamptz NOT NULL,
          updated_at    timestamptz NOT NULL,
          CONSTRAINT ux_subscriptions_user_region UNIQUE (user_id, region_id),
          CONSTRAINT ck_subscriptions_rules CHECK (rule_ids IS NULL OR cardinality(rule_ids) BETWEEN 1 AND 11)
        );

        CREATE TABLE IF NOT EXISTS refresh_tokens (
          id                uuid        PRIMARY KEY,
          user_id           uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
          family_id         uuid        NOT NULL,
          token_hash        bytea       NOT NULL,
          created_at        timestamptz NOT NULL,
          expires_at        timestamptz NOT NULL,
          family_expires_at timestamptz NOT NULL,
          revoked_at        timestamptz NULL,
          revoked_reason    text        NULL
                            CHECK (revoked_reason IN ('rotated','logout','reuse-detected','password-changed','disabled','role-changed')),
          CONSTRAINT ux_refresh_tokens_hash UNIQUE (token_hash)
        );

        CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_active ON refresh_tokens (user_id) WHERE revoked_at IS NULL;
        CREATE INDEX IF NOT EXISTS ix_refresh_tokens_family ON refresh_tokens (family_id);

        CREATE TABLE IF NOT EXISTS login_throttle (
          email_key        bytea       PRIMARY KEY,
          failures         integer     NOT NULL,
          last_failure_at  timestamptz NOT NULL,
          locked_until     timestamptz NULL
        );

        -- Tầng 2: API key. Chỉ lưu SHA-256 của phần secret; key_id là phần công khai dùng để tra cứu.
        CREATE TABLE IF NOT EXISTS api_keys (
          id           uuid        PRIMARY KEY,
          user_id      uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
          key_id       text        NOT NULL,
          secret_hash  bytea       NOT NULL,
          name         text        NOT NULL,
          -- Dùng ARRAY[...], KHÔNG dùng literal mảng có ngoặc nhọn: ExecuteSqlRawAsync coi ngoặc nhọn là chỗ giữ tham số (FormatException).
          scopes       text[]      NOT NULL DEFAULT ARRAY['read'],
          created_at   timestamptz NOT NULL,
          last_used_at timestamptz NULL,
          revoked_at   timestamptz NULL,
          CONSTRAINT ux_api_keys_key_id UNIQUE (key_id)
        );

        CREATE INDEX IF NOT EXISTS ix_api_keys_user ON api_keys (user_id);
        """;

    public static async Task EnsureSchemaAsync(IdentityDbContext db, CancellationToken ct = default)
    {
        // Giữ bảng giữ chỗ Phase 0 cho database mới (không làm gì nếu database đã có bảng).
        await db.Database.EnsureCreatedAsync(ct);

        await db.Database.ExecuteSqlRawAsync(Sql, ct);
    }
}
