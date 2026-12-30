# MedCounter Razor

A small Razor Pages tally app that stores count runs. 
Created as exercise in Copilot supported ~~slop generation~~ programming, also I was curious how fast I can ~~cannibalize~~ redo my own old idea.
## Run

From the solution directory:

```powershell
dotnet run --project .\MedCounterRazor\MedCounterRazor.csproj
```

## Local data

The app creates `App_Data\medcounter.db` under its content root. Each browser keeps its active run in a 30-day cookie. Runs can use Custom mode, with editable names for nine counters and a configurable target, or Blood smear mode, with a patient type and a fixed 100-cell differential. Leaving or reloading the counter discards an unfinished run; completed runs are archived when a clean run starts. The Reset counts button explicitly archives the current run and starts a clean Custom run with default names and target. Archived runs and their results are available on the Saved results page.

Back up the database file with the app stopped. The database is local and unencrypted; do not put patient names or other identifying health information in it, and do not treat these tallies as a diagnostic record.
