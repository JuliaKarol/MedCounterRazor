using System.Text;

namespace MedCounterRazor.Models;

public static class CategoryNameSanitizer
{
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var sanitized = new StringBuilder(name.Length);
        foreach (var character in name.Normalize(NormalizationForm.FormKC))
        {
            if (!char.IsControl(character) && character is not '<' and not '>')
            {
                sanitized.Append(character);
            }
        }

        return sanitized.ToString().Trim();
    }
}
