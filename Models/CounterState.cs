namespace MedCounterRazor.Models;

public sealed class CounterState
{
    public Guid Id { get; set; }
    public int Target { get; set; } = 100;
    public CounterMode Mode { get; set; } = CounterMode.Custom;
    public PatientType? PatientType { get; set; }
    public List<string> CategoryNames { get; set; } = Enumerable.Range(1, 9).Select(index => $"Category {index}").ToList();
    public List<int> Counts { get; set; } = new int[9].ToList();
    public DateTime StartedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? EndedAtUtc { get; set; }

    public int Total => Counts.Sum();
}
