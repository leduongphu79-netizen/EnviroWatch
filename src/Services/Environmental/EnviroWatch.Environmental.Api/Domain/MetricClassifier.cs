namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Port của <c>classify()</c> trong <c>prototype/src/metrics.js</c>.</summary>
public static class MetricClassifier
{
    /// <summary>
    /// Dải đầu tiên có <c>value &lt;= UpTo</c>. Giá trị nhỏ hơn mọi cận (ví dụ nhiệt độ âm) rơi vào dải đầu.
    /// Không làm tròn trước (giữ đúng prototype, dù EPA cắt PM2.5 về 0,1 — design §5.1).
    /// </summary>
    /// <returns>null nếu metric lạ hoặc value không hữu hạn — API trả <c>category: null</c> thay vì đoán.</returns>
    public static Category? Classify(string metric, double value)
    {
        var def = MetricDefinitions.Find(metric);
        if (def is null || !double.IsFinite(value))
        {
            return null;
        }

        foreach (var band in def.Bands)
        {
            if (band.UpTo is null || value <= band.UpTo.Value)
            {
                return new Category(band.Label, band.Level, CategoryPalette.ForLevel(band.Level));
            }
        }

        // Không tới được: dải cuối luôn là vô cực. Giữ như prototype phòng khi bảng bị sửa sai.
        var last = def.Bands[^1];
        return new Category(last.Label, last.Level, CategoryPalette.ForLevel(last.Level));
    }
}
