using System.Globalization;
using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.Modules.Platform.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Schools.Infrastructure;

/// <summary>Settings other modules act on; defaults apply until the school saves its settings.</summary>
internal sealed class SchoolSettingsReader(SchoolsDbContext db, ITenantContext tenant, ITenantDirectory tenants) : ISchoolSettingsReader
{
    public async Task<SchoolSettingsInfo> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        TenantSettingsDto dto;
        using (tenant.Scope(tenantId))
        {
            var record = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);
            dto = record is not null
                ? JsonSerializer.Deserialize<TenantSettingsDto>(record.Json, JsonDefaults.Options)!
                : TenantSettingsDto.Default((await tenants.FindAsync(tenantId, cancellationToken))?.Name ?? "School");
        }

        var windows = dto.Dismissal.Windows
            .Select(w => new DismissalWindowInfo(w.DayOfWeek,
                TimeOnly.ParseExact(w.OpensAt, "HH:mm", CultureInfo.InvariantCulture),
                TimeOnly.ParseExact(w.ClosesAt, "HH:mm", CultureInfo.InvariantCulture)))
            .ToList();
        var t = dto.Dismissal.Timeouts;
        return new SchoolSettingsInfo(windows, dto.LocationRule.Enabled, dto.Branding.LogoUrl, dto.Branding.PrimaryColor)
        {
            SchoolName = dto.Branding.DisplayName,
            SentOutStepEnabled = dto.Dismissal.SentOutStepEnabled,
            SentOutReminderMinutes = t.SentOutReminderMinutes,
            SentOutExceptionMinutes = t.SentOutExceptionMinutes,
            RequestedStaleMinutes = t.RequestedStaleMinutes,
            EndOfDayTime = TimeOnly.TryParseExact(t.EndOfDayTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var eod) ? eod : new TimeOnly(17, 0),
            LocationCenterLat = dto.LocationRule.Center?.Lat,
            LocationCenterLng = dto.LocationRule.Center?.Lng,
            LocationRadiusMeters = dto.LocationRule.RadiusMeters,
            LocationMaxAccuracyMeters = dto.LocationRule.MaxAccuracyMeters,
            DisplayNameFormat = dto.Display.NameFormat,
            DisplayShowClass = dto.Display.ShowClass,
            DisplayShowSection = dto.Display.ShowSection,
            DisplayTheme = dto.Display.Theme,
            Languages = dto.EnabledLanguages,
            DefaultLanguage = dto.Locale,
        };
    }
}

internal sealed class SchoolClassDirectory(SchoolsDbContext db, ITenantContext tenant) : ISchoolClassDirectory
{
    public async Task<IReadOnlyList<ClassLabelInfo>> ListAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var _ = tenant.Scope(tenantId);
        var classes = await db.Classes.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(cancellationToken);
        var sections = await db.Sections.AsNoTracking().ToListAsync(cancellationToken);
        return classes.Select(c => new ClassLabelInfo(c.Id, c.Name, c.SortOrder,
                sections.Where(s => s.ClassId == c.Id).Select(s => s.Name).Order(NumericStringComparer.Instance).ToList()))
            .ToList();
    }
}

/// <summary>"2" sorts before "10" (sections like 1A, 1B, 10A).</summary>
internal sealed class NumericStringComparer : IComparer<string>
{
    public static readonly NumericStringComparer Instance = new();

    public int Compare(string? x, string? y) => string.Compare(x, y, CultureInfo.InvariantCulture, CompareOptions.NumericOrdering);
}
