using System.Diagnostics.Metrics;
using Quiz.Infrastructure.Observability;

namespace Quiz.Realtime.Observability;

public sealed class RealtimeMetrics : IDisposable
{
    private readonly Meter _meter = new(QuizTelemetry.RealtimeMeter);
    private long _connectedPlayersValue;

    public RealtimeMetrics()
    {
        _meter.CreateObservableGauge(
            "connected_players_total",
            () => Interlocked.Read(ref _connectedPlayersValue),
            description: "Current player SignalR connections on this Realtime replica.");
    }

    public void PlayerConnected() => Interlocked.Increment(ref _connectedPlayersValue);

    public void PlayerDisconnected() => Interlocked.Decrement(ref _connectedPlayersValue);

    public void Dispose() => _meter.Dispose();
}
