namespace EnviroWatch.Ingestion.Worker.Domain;

/// <summary>Lỗi "có chủ đích" của một nguồn dữ liệu (HTTP lỗi, trạm quá cũ, WAQI status=error...).</summary>
/// <remarks>Message KHÔNG BAO GIỜ được chứa URL đầy đủ hay token.</remarks>
public sealed class DataSourceException : Exception
{
    public DataSourceException(string message) : base(message)
    {
    }

    public DataSourceException(string message, Exception? inner) : base(message, inner)
    {
    }
}
