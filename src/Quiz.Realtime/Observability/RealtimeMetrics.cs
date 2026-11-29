using Prometheus;

namespace Quiz.Realtime.Observability;

public sealed class RealtimeMetrics
{
    private static readonly Gauge ConnectedPlayers = Metrics.CreateGauge(
        "connected_players_total",
        "Current number of connected player SignalR connections on this Realtime replica.");

    public void PlayerConnected() => ConnectedPlayers.Inc();

    public void PlayerDisconnected() => ConnectedPlayers.Dec();
}
