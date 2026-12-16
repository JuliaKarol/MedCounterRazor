using MedCounterRazor.Models;
using MedCounterRazor.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MedCounterRazor.Pages;

public class IndexModel(CounterStore counterStore) : PageModel
{
    private const string RunCookieName = "medcounter-run";
    private const int MaximumTarget = 100_000;

    [BindProperty]
    public int Target { get; set; } = 100;

    public CounterState State { get; private set; } = new();
    public IReadOnlyList<CounterState> RecentRuns { get; private set; } = [];
    public string? StatusMessage { get; private set; }
    public double ProgressPercent => State.Target == 0 ? 0 : Math.Min(100, State.Total * 100d / State.Target);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;
        await LoadRecentRunsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostSetTargetAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        if (!ModelState.IsValid || Target is < 1 or > MaximumTarget)
        {
            ModelState.AddModelError(nameof(Target), $"Enter a whole-number target from 1 to {MaximumTarget:N0}.");
            await LoadRecentRunsAsync(cancellationToken);
            return Page();
        }

        if (!await counterStore.TrySetTargetAsync(State.Id, Target, cancellationToken))
        {
            State = await counterStore.GetRunAsync(State.Id, cancellationToken)
                ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
            Target = State.Target;
            ModelState.AddModelError(nameof(Target), "The target cannot be less than the count already recorded. Reset first to start a new count.");
            await LoadRecentRunsAsync(cancellationToken);
            return Page();
        }

        State = await counterStore.GetRunAsync(State.Id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
        Target = State.Target;
        StatusMessage = "Target updated.";
        await LoadRecentRunsAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostCountAsync(int category, CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;

        if (category < 0 || category >= State.Counts.Count)
        {
            return BadRequest("The requested counter category does not exist.");
        }

        var targetWasReached = State.Total >= State.Target;
        State = await counterStore.IncrementAsync(State.Id, category, cancellationToken);
        StatusMessage = State.Total == State.Target && !targetWasReached
            ? "Target reached."
            : targetWasReached ? "Target reached. Set a higher target or reset to continue." : null;

        if (Request.Headers.XRequestedWith == "XMLHttpRequest")
        {
            return new JsonResult(new
            {
                total = State.Total,
                target = State.Target,
                counts = State.Counts,
                progressPercent = ProgressPercent,
                statusMessage = StatusMessage,
                targetReached = State.Total >= State.Target
            });
        }

        await LoadRecentRunsAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostResetAsync(CancellationToken cancellationToken)
    {
        var previousRun = await LoadCurrentRunAsync(cancellationToken);
        State = await counterStore.ResetAsync(previousRun.Id, cancellationToken);
        Target = State.Target;
        SetRunCookie(State.Id);
        StatusMessage = "Counts reset. The previous run has been saved.";
        await LoadRecentRunsAsync(cancellationToken);
        return Page();
    }

    private async Task<CounterState> LoadCurrentRunAsync(CancellationToken cancellationToken)
    {
        if (Request.Cookies.TryGetValue(RunCookieName, out var cookieValue)
            && Guid.TryParseExact(cookieValue, "N", out var runId))
        {
            var existingRun = await counterStore.GetRunAsync(runId, cancellationToken);
            if (existingRun is not null)
            {
                return existingRun;
            }
        }

        var newRun = await counterStore.CreateRunAsync(100, cancellationToken);
        SetRunCookie(newRun.Id);
        return newRun;
    }

    private void SetRunCookie(Guid runId)
    {
        Response.Cookies.Append(RunCookieName, runId.ToString("N"), new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddDays(30),
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps
        });
    }

    private async Task LoadRecentRunsAsync(CancellationToken cancellationToken)
    {
        RecentRuns = await counterStore.GetRecentRunsAsync(10, cancellationToken);
    }
}
