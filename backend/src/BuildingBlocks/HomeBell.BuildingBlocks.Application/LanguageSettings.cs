using HomeBell.BuildingBlocks.Domain.Localization;

namespace HomeBell.BuildingBlocks.Application;

/// <summary>Languages on this deployment (section <c>Languages</c>, ADR-0022). Read by Identity and Schools.</summary>
public sealed class LanguageSettings
{
    /// <summary>
    /// Lets schools and people choose draft (not yet reviewed) languages. On in Development and tests only; real
    /// schools see a language once a native speaker has reviewed it.
    /// </summary>
    public bool AllowDrafts { get; set; }

    public bool IsAllowed(string? code) => Languages.IsAllowed(code, AllowDrafts);

    /// <summary>VALIDATION_FAILED unless <paramref name="code"/> is a language this deployment offers.</summary>
    public Validator Check(Validator v, string field, string? code) =>
        v.Must(code is null || IsAllowed(code), field, "invalid_value",
            $"Use one of: {string.Join(", ", Languages.All.Where(IsAllowed))}.");
}
