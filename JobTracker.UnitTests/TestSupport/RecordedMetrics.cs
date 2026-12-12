using System.Diagnostics.Metrics;
using JobTracker.Monitoring;
using JobTracker.Services;
using Microsoft.Extensions.DependencyInjection;

namespace JobTracker.UnitTests.TestSupport;

public sealed class RecordedMetrics : IDisposable
{
    private readonly ServiceProvider services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly MeterListener listener = new();
    private readonly List<(string Name, long Value, string? Tag)> measurements = [];

    public RecordedMetrics(ActiveImports? activeImports = null)
    {
        var meterFactory = services.GetRequiredService<IMeterFactory>();
        // only listen to our own factory, other tests may run at the same time
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Scope == meterFactory)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
        listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Add(instrument, value, tags));
        listener.Start();
        Metrics = new JobTrackerMetrics(meterFactory, activeImports ?? new ActiveImports());
    }

    public JobTrackerMetrics Metrics { get; }

    public long Total(string name, string? tag = null)
    {
        listener.RecordObservableInstruments();
        return measurements.Where(m => m.Name == name && (tag is null || m.Tag == tag)).Sum(m => m.Value);
    }

    public void Dispose()
    {
        listener.Dispose();
        services.Dispose();
    }

    private void Add(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags) =>
        measurements.Add((instrument.Name, value, tags.Length > 0 ? tags[0].Value?.ToString() : null));
}
