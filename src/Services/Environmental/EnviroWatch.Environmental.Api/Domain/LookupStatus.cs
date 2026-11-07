namespace EnviroWatch.Environmental.Api.Domain;

public enum LookupStatus
{
    Found,

    /// <summary>Sai định dạng → HTTP 400.</summary>
    Invalid,

    /// <summary>Đúng định dạng nhưng không có trong catalog → HTTP 404.</summary>
    NotFound,
}
