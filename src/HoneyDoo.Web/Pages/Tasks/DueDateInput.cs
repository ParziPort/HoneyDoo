using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HoneyDoo.Web.Pages.Tasks;

internal static class DueDateInput
{
    public static string? Format(DateTime? value) =>
        value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // A missing field on an existing task must never be interpreted as a request to clear it.
    public static DateOnly? Parse(string? value, ModelStateDictionary state, bool allowOmission = false)
    {
        const string field = "DueDate";
        if (value is null && !allowOmission)
            state.AddModelError(field, "Submit the due date field. Leave it blank to remove the date.");

        if (string.IsNullOrWhiteSpace(value)) return null;

        if (value.Length == 10 &&
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;

        state.AddModelError(field, "Enter a valid date in YYYY-MM-DD format, or leave it blank.");
        return null;
    }
}
