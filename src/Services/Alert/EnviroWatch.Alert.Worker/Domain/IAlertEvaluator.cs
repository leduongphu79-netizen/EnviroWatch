namespace EnviroWatch.Alert.Worker.Domain;

public interface IAlertEvaluator
{
    /// <summary>Trả về các luật thỏa TẤT CẢ điều kiện trên snapshot, theo thứ tự khai báo trong catalog.</summary>
    IReadOnlyList<TriggeredAlert> Evaluate(MetricSnapshot snapshot);
}
