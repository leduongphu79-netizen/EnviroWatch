using EnviroWatch.Contracts.Regions;
using EnviroWatch.Ingestion.Worker.Domain;
using EnviroWatch.Ingestion.Worker.Domain.Simulation;

namespace EnviroWatch.Ingestion.Worker.Adapters;

/// <summary>
/// Adapter mô phỏng. <c>simulated</c>: đủ 13 metric (chế độ Simulated).
/// <c>simulated-noise</c> với <c>only = {noise}</c>: chỉ độ ồn (chế độ Live — chưa có nguồn thật).
/// </summary>
public sealed class SimulatedAdapter : IDataSourceAdapter
{
    private readonly IReadOnlySet<string>? _only;

    public SimulatedAdapter(string name = Sources.Simulated, IReadOnlySet<string>? only = null)
    {
        Name = name;
        _only = only;
    }

    public string Name { get; }

    public Task<IReadOnlyList<RawMeasurement>> FetchAsync(Region region, DateTimeOffset now, CancellationToken ct)
    {
        IReadOnlyList<RawMeasurement> result = EnvironmentSimulator.Generate(region, now, Name)
            .Where(m => _only is null || _only.Contains(m.Metric))
            .ToList();
        return Task.FromResult(result);
    }
}
