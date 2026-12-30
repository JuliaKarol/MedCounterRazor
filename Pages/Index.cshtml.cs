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

    [BindProperty]
    public PatientType? PatientType { get; set; }

    [BindProperty]
    public CounterMode Mode { get; set; } = CounterMode.Custom;

    [BindProperty]
    public List<string> CategoryNames { get; set; } = Enumerable.Range(1, 9).Select(index => $"Category {index}").ToList();

    public CounterState State { get; private set; } = new();
    public string? StatusMessage { get; private set; }
    public IReadOnlyList<LeukogramReference> PatientTypeReferences => State.PatientType is { } patientType
        ? LeukogramReferences.ForPatientType(patientType)
        : [];
    public string? PatientTypeReferenceGroup => State.PatientType is { } patientType
        ? LeukogramReferences.ReferenceGroup(patientType)
        : null;
    public double ProgressPercent => State.Target == 0 ? 0 : Math.Min(100, State.Total * 100d / State.Target);
    public bool CategoryNamesSaved { get; private set; }
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (Request.Cookies.TryGetValue(RunCookieName, out var cookieValue)
            && Guid.TryParseExact(cookieValue, "N", out var runId)
            && await counterStore.GetRunAsync(runId, cancellationToken) is { EndedAtUtc: null } existingRun)
        {
            if (existingRun.Total < existingRun.Target
                && await counterStore.DiscardUnfinishedRunAsync(existingRun.Id, cancellationToken))
            {
                State = await counterStore.CreateRunAsync(100, cancellationToken);
            }
            else
            {
                var latestRun = await counterStore.GetRunAsync(existingRun.Id, cancellationToken);
                State = latestRun is { EndedAtUtc: null } && latestRun.Total >= latestRun.Target
                    ? await counterStore.ResetAsync(latestRun.Id, cancellationToken)
                    : await counterStore.CreateRunAsync(100, cancellationToken);
            }
        }
        else
        {
            State = await counterStore.CreateRunAsync(100, cancellationToken);
        }

        SetRunCookie(State.Id);
        Target = State.Target;
        PatientType = State.PatientType;
        Mode = State.Mode;
        CategoryNames = [.. State.CategoryNames];
    }

    public async Task<IActionResult> OnPostSetTargetAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        PatientType = State.PatientType;
        Mode = State.Mode;
        CategoryNames = [.. State.CategoryNames];
        if (State.Mode != CounterMode.Custom)
        {
            Target = 100;
            ModelState.AddModelError(nameof(Target), "The target is fixed at 100 cells in Blood smear mode.");
            return Page();
        }

        if (!ModelState.IsValid || Target is < 1 or > MaximumTarget)
        {
            ModelState.AddModelError(nameof(Target), $"Enter a whole-number target from 1 to {MaximumTarget:N0}.");
            return Page();
        }

        if (!await counterStore.TrySetTargetAsync(State.Id, Target, cancellationToken))
        {
            State = await counterStore.GetRunAsync(State.Id, cancellationToken)
                ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
            Target = State.Target;
            ModelState.AddModelError(nameof(Target), "The target cannot be less than the count already recorded. Reset first to start a new count.");
            return Page();
        }

        State = await counterStore.GetRunAsync(State.Id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
        Target = State.Target;
        StatusMessage = "Target updated.";
        return Page();
    }

    public async Task<IActionResult> OnPostSetModeAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;
        PatientType = State.PatientType;
        CategoryNames = [.. State.CategoryNames];

        if (!ModelState.IsValid || !Enum.IsDefined(Mode))
        {
            Mode = State.Mode;
            ModelState.Remove(nameof(Mode));
            ModelState.AddModelError(nameof(Mode), "Choose Custom or Blood smear.");
            return Page();
        }

        if (!await counterStore.SetCounterModeAsync(State.Id, Mode, cancellationToken))
        {
            Mode = State.Mode;
            ModelState.Remove(nameof(Mode));
            ModelState.AddModelError(nameof(Mode), "Reset the counter before changing mode.");
            return Page();
        }

        State = await counterStore.GetRunAsync(State.Id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
        Mode = State.Mode;
        PatientType = State.PatientType;
        Target = State.Target;
        StatusMessage = "Counter mode saved.";
        return Page();
    }

    public async Task<IActionResult> OnPostSetCategoryNamesAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;
        Mode = State.Mode;
        PatientType = State.PatientType;

        if (State.Mode != CounterMode.Custom)
        {
            return BadRequest("Custom category names are only available in Custom mode.");
        }

        if (CategoryNames is null)
        {
            CategoryNames = [.. State.CategoryNames];
            ModelState.AddModelError(nameof(CategoryNames), "Enter a name of up to 40 characters for all nine buttons.");
            return Page();
        }

        CategoryNames = CategoryNames.Select(CategoryNameSanitizer.Sanitize).ToList();
        if (CategoryNames.Count != 9 || CategoryNames.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 40))
        {
            ModelState.AddModelError(nameof(CategoryNames), "Enter a name of up to 40 characters for all nine buttons.");
            CategoryNames = CategoryNames.Take(9).Concat(Enumerable.Repeat(string.Empty, 9)).Take(9).ToList();
            return Page();
        }

        if (!await counterStore.SetCategoryNamesAsync(State.Id, CategoryNames, cancellationToken))
        {
            CategoryNames = [.. State.CategoryNames];
            ModelState.AddModelError(nameof(CategoryNames), "Custom button names could not be saved.");
            return Page();
        }

        State = await counterStore.GetRunAsync(State.Id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
        CategoryNames = [.. State.CategoryNames];
        CategoryNamesSaved = true;
        StatusMessage = "Button names saved.";
        return Page();
    }

    public async Task<IActionResult> OnPostSetPatientTypeAsync(CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;
        Mode = State.Mode;
        CategoryNames = [.. State.CategoryNames];

        if (State.Mode != CounterMode.BloodSmear)
        {
            return BadRequest("Patient type is only available in Blood smear mode.");
        }

        if (!ModelState.IsValid || (PatientType is not null && !Enum.IsDefined(PatientType.Value)))
        {
            ModelState.AddModelError(nameof(PatientType), "Choose Adult, Child, Newborn, or no patient type.");
            return Page();
        }

        if (PatientType != State.PatientType && State.Total > 0)
        {
            ModelState.Remove(nameof(PatientType));
            PatientType = State.PatientType;
            ModelState.AddModelError(nameof(PatientType), "Reset the counter before changing patient type.");
            return Page();
        }

        if (!await counterStore.SetPatientTypeAsync(State.Id, PatientType, cancellationToken))
        {
            ModelState.Remove(nameof(PatientType));
            PatientType = State.PatientType;
            ModelState.AddModelError(nameof(PatientType), "Reset the counter before changing patient type.");
            return Page();
        }

        State = await counterStore.GetRunAsync(State.Id, cancellationToken)
            ?? throw new InvalidOperationException("The active count run no longer exists in the database.");
        PatientType = State.PatientType;
        StatusMessage = "Patient type saved.";
        return Page();
    }

    public async Task<IActionResult> OnPostCountAsync(int category, CancellationToken cancellationToken)
    {
        State = await LoadCurrentRunAsync(cancellationToken);
        Target = State.Target;
        PatientType = State.PatientType;
        Mode = State.Mode;
        CategoryNames = [.. State.CategoryNames];

        var categoryCount = State.Mode == CounterMode.Custom
            ? State.Counts.Count
            : State.PatientType is null ? 0 : PatientTypeReferences.Count;
        if (category < 0 || category >= categoryCount)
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
                categoryNames = State.Mode == CounterMode.Custom
                    ? State.CategoryNames.ToArray()
                    : PatientTypeReferences.Select(reference => reference.CellType).ToArray(),
                patientType = State.PatientType?.ToString(),
                mode = State.Mode.ToString(),
                progressPercent = ProgressPercent,
                statusMessage = StatusMessage,
                targetReached = State.Total >= State.Target
            });
        }

        return Page();
    }

    public async Task<IActionResult> OnPostDiscardAsync(CancellationToken cancellationToken)
    {
        if (Request.Cookies.TryGetValue(RunCookieName, out var cookieValue)
            && Guid.TryParseExact(cookieValue, "N", out var runId))
        {
            await counterStore.DiscardUnfinishedRunAsync(runId, cancellationToken);
        }

        return new StatusCodeResult(StatusCodes.Status204NoContent);
    }

    public Task<IActionResult> OnPostSaveUnfinishedAsync(CancellationToken cancellationToken) =>
        SaveCurrentRunAndStartFreshAsync("Unfinished run saved; a clean Custom run is ready.", cancellationToken);

    public Task<IActionResult> OnPostResetAsync(CancellationToken cancellationToken) =>
        SaveCurrentRunAndStartFreshAsync("Counter reset. The previous run has been saved; a clean Custom run is ready.", cancellationToken);

    private async Task<IActionResult> SaveCurrentRunAndStartFreshAsync(string statusMessage, CancellationToken cancellationToken)
    {
        var previousRun = await LoadCurrentRunAsync(cancellationToken);
        State = await counterStore.ResetAsync(previousRun.Id, cancellationToken);
        Target = State.Target;
        PatientType = State.PatientType;
        Mode = State.Mode;
        CategoryNames = [.. State.CategoryNames];
        SetRunCookie(State.Id);
        StatusMessage = statusMessage;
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
}
