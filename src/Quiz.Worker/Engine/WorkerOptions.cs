namespace Quiz.Worker.Engine;

public sealed class WorkerOptions
{
    public const string Section = "Worker";

    public TimeSpan LeaseTtl { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan CloseGrace { get; set; } = TimeSpan.FromMilliseconds(500);

    public TimeSpan MaintenanceInterval { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan StuckAfter { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan AbandonAfter { get; set; } = TimeSpan.FromHours(1);
}
