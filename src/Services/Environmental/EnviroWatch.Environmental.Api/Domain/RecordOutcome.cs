namespace EnviroWatch.Environmental.Api.Domain;

public enum RecordOutcome
{
    Inserted,
    Duplicate,

    /// <summary>Trùng khóa nhưng khác giá trị: bản đầu được giữ, có log Warning.</summary>
    ConflictingDuplicate,
    Rejected,
}
