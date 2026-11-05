namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>Một điều kiện của luật, như trong <c>AlertRuleCatalog</c> của Alert.</summary>
public sealed record RuleCondition(string Metric, string Comparator, double Threshold);
