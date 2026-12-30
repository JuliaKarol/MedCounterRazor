using MedCounterRazor.Models;
using MedCounterRazor.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MedCounterRazor.Pages;

public class SavedResultsModel(CounterStore counterStore) : PageModel
{
    [BindProperty]
    public List<Guid> SelectedRunIds { get; set; } = [];

    [TempData]
    public string? StatusMessage { get; set; }

    public IReadOnlyList<CounterState> SavedRuns { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        SavedRuns = await counterStore.GetSavedRunsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostDeleteSelectedAsync(CancellationToken cancellationToken)
    {
        if (SelectedRunIds.Count == 0)
        {
            StatusMessage = "Select at least one saved result to delete.";
            return RedirectToPage();
        }

        var deletedCount = await counterStore.DeleteSavedRunsAsync(SelectedRunIds, cancellationToken);
        StatusMessage = $"Deleted {deletedCount} saved result{(deletedCount == 1 ? "" : "s")}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAllAsync(CancellationToken cancellationToken)
    {
        var deletedCount = await counterStore.DeleteAllSavedRunsAsync(cancellationToken);
        StatusMessage = $"Deleted {deletedCount} saved result{(deletedCount == 1 ? "" : "s")}.";
        return RedirectToPage();
    }
}
