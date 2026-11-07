namespace EnviroWatch.Environmental.Api.Hosting;

/// <summary>
/// Tên policy dành sẵn cho Phase 2 (design §7). Phase 1 CHƯA đăng ký policy nào và các endpoint đọc là công khai
/// phía sau Gateway. Bật JWT = AddAuthentication().AddJwtBearer + AddAuthorization(policy này) +
/// <c>.RequireAuthorization(Read)</c> trên route group <c>/api/v1</c> trong Program.cs — handler không phải sửa.
/// </summary>
public static class EnvironmentalPolicies
{
    public const string Read = "environmental:read";
}
