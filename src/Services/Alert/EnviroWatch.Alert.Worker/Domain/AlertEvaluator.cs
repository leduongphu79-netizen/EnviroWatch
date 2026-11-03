namespace EnviroWatch.Alert.Worker.Domain;

/// <summary>
/// Cài đặt 1-1 của hàm <c>evaluate(latest, rules)</c> trong <c>prototype/src/alerts.js</c>.
/// </summary>
public sealed class AlertEvaluator : IAlertEvaluator
{
    private readonly IReadOnlyList<IAlertRule> _rules;

    public AlertEvaluator() : this(AlertRuleCatalog.Default)
    {
    }

    public AlertEvaluator(IReadOnlyList<IAlertRule> rules) => _rules = rules;

    public IReadOnlyList<TriggeredAlert> Evaluate(MetricSnapshot snapshot)
    {
        var triggered = new List<TriggeredAlert>();

        foreach (var rule in _rules)
        {
            var evaluated = new List<EvaluatedCondition>(rule.Conditions.Count);
            var allMet = true;

            foreach (var condition in rule.Conditions)
            {
                // Metric thiếu trong snapshot => điều kiện KHÔNG thỏa => luật không kích hoạt.
                if (!snapshot.TryGet(condition.Metric, out var actual) || !condition.IsMet(actual))
                {
                    allMet = false;
                    break;
                }

                evaluated.Add(new EvaluatedCondition(condition.Metric, condition.Op, condition.Threshold, actual));
            }

            if (allMet)
            {
                triggered.Add(new TriggeredAlert(
                    rule.Id,
                    rule.Code,
                    rule.Name,
                    rule.Severity,
                    rule.IsComposite,
                    rule.Advice,
                    evaluated));
            }
        }

        return triggered;
    }
}
