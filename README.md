# MedCounter Razor

A small Razor Pages tally app that stores count runs in SQLite.

## Run

From the solution directory:

```powershell
dotnet run --project .\MedCounterRazor\MedCounterRazor.csproj
```

## Local data

The app creates `App_Data\medcounter.db` under its content root. Each browser keeps its active run in a 30-day cookie. Resetting archives the current category totals and starts a new run; it does not delete the previous run. The page shows the ten most recent saved runs.

Back up the database file with the app stopped. The database is local and unencrypted; do not put patient names or other identifying health information in it, and do not treat these tallies as a diagnostic record.
