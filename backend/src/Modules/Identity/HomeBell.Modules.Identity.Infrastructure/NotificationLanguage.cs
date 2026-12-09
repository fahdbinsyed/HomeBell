using HomeBell.BuildingBlocks.Domain.Localization;
using HomeBell.Modules.Notifications.Contracts;
using HomeBell.Modules.Schools.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>Picks the language of one person's notification from their choice and the school's languages (ADR-0022).</summary>
internal sealed class NotificationLanguage(IdentityDbContext db, ISchoolSettingsReader settings) : INotificationLanguage
{
    public async Task<string> ForAsync(Guid userId, Guid? tenantId, CancellationToken cancellationToken)
    {
        var chosen = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Locale).FirstOrDefaultAsync(cancellationToken);
        if (tenantId is not { } id)
        {
            return Languages.Pick(chosen, null, null);
        }

        var school = await settings.GetAsync(id, cancellationToken);
        return Languages.Pick(chosen, school.Languages, school.DefaultLanguage);
    }
}
