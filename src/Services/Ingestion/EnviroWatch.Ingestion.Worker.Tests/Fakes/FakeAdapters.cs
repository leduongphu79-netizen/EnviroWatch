using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;

namespace EnviroWatch.Ingestion.Worker.Tests.Fakes;

/// <summary>Adapter luôn ném — mô phỏng "network down".</summary>
public sealed class BrokenAdapter : IDataSourceAdapter
{
    public BrokenAdapter(string name = Sources.OpenMeteo, string message = "network down")
    {
        Name = name;
        Message = message;
    }

    public string Name { get; }

    public string Message { get; }

    public Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct) =>
        throw new HttpRequestException(Message);
}

/// <summary>Adapter trả danh sách cố định với source = tên adapter.</summary>
public sealed class FixedAdapter : IDataSourceAdapter
{
    private readonly (string Metric, double Value)[] _values;

    public FixedAdapter(string name, params (string Metric, double Value)[] values)
    {
        Name = name;
        _values = values;
    }

    public string Name { get; }

    public Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<RawMeasurement> list = _values.Select(v => new RawMeasurement(v.Metric, v.Value, Name)).ToList();
        return Task.FromResult(list);
    }
}
