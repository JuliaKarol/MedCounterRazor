namespace MedCounterRazor.Models;

public sealed class CounterState
{
    public Guid Id { get; set; }
    public int Target { get; set; } = 100;
    public List<int> Counts { get; set; } = new int[9].ToList();
    public DateTime StartedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }

    public int Total => Counts.Sum();
}
