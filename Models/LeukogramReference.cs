namespace MedCounterRazor.Models;

public sealed record LeukogramReference(string CellType, int MinimumPercent, int MaximumPercent);

public static class LeukogramReferences
{
    private static readonly IReadOnlyList<LeukogramReference> InfantRanges =
    [
        new("Band neutrophils", 0, 8),
        new("Segmented neutrophils", 17, 60),
        new("Eosinophils", 1, 5),
        new("Basophils", 0, 1),
        new("Monocytes", 1, 11),
        new("Lymphocytes", 20, 70)
    ];

    private static readonly IReadOnlyList<LeukogramReference> ChildRanges =
    [
        new("Band neutrophils", 3, 6),
        new("Segmented neutrophils", 25, 60),
        new("Eosinophils", 1, 5),
        new("Basophils", 0, 1),
        new("Monocytes", 1, 6),
        new("Lymphocytes", 25, 50)
    ];

    private static readonly IReadOnlyList<LeukogramReference> AdultRanges =
    [
        new("Band neutrophils", 3, 5),
        new("Segmented neutrophils", 50, 70),
        new("Eosinophils", 2, 4),
        new("Basophils", 0, 1),
        new("Monocytes", 2, 8),
        new("Lymphocytes", 25, 40)
    ];

    public static IReadOnlyList<LeukogramReference> ForPatientType(PatientType patientType) => patientType switch
    {
        PatientType.Adult => AdultRanges,
        PatientType.Child => ChildRanges,
        PatientType.Newborn => InfantRanges,
        _ => throw new ArgumentOutOfRangeException(nameof(patientType))
    };

    public static string ReferenceGroup(PatientType patientType) => patientType switch
    {
        PatientType.Adult => "adults",
        PatientType.Child => "children",
        PatientType.Newborn => "infants (the closest group listed)",
        _ => throw new ArgumentOutOfRangeException(nameof(patientType))
    };
}
