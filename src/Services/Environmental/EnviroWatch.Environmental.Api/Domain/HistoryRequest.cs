namespace EnviroWatch.Environmental.Api.Domain;

public sealed record HistoryRequest(MetricDefinition Metric, int Hours);
