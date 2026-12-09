using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>
/// First platform owner of an empty deployment (<c>--invite-owner</c>). Sends the same invitation as the console's
/// "invite user" (set a password within 7 days, then two-step sign-in). Refuses once any super admin exists, invited
/// or active, so it cannot be used to add accounts to a running deployment.
/// </summary>
public sealed class PlatformOwnerBootstrap(IdentityDbContext db, IUnitOfWork uow, IEmailSender email, IAuditWriter audit,
    IClock clock, StaffAuthOptions options)
{
    /// <summary>Returns false (and changes nothing) when a super admin already exists.</summary>
    public async Task<bool> InviteAsync(string emailAddress, string fullName, CancellationToken cancellationToken)
    {
        new Validator()
            .Required("email", emailAddress).MaxLength("email", emailAddress, 254)
            .Must(emailAddress.Contains('@', StringComparison.Ordinal), "email", "format", "Not an email address.")
            .Required("fullName", fullName).MaxLength("fullName", fullName, 120)
            .ThrowIfInvalid();

        var key = emailAddress.Trim().ToLowerInvariant();
        var token = IdentityCrypto.NewToken();
        var created = await uow.ExecuteAsync(async t =>
        {
            if (await db.PlatformRoles.AnyAsync(r => r.Role == PlatformRole.PlatformSuperAdmin, t))
            {
                return false;
            }

            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == key, t);
            if (user is null)
            {
                user = new UserAccount(Guid.CreateVersion7(), fullName.Trim(), key, null, clock.UtcNow);
                db.Users.Add(user);
            }

            db.PlatformRoles.Add(new PlatformRoleAssignment(user.Id, PlatformRole.PlatformSuperAdmin));
            db.PasswordResets.Add(new PasswordResetToken(Guid.CreateVersion7(), user.Id, IdentityCrypto.Sha256(token), clock.UtcNow.AddDays(7)));
            audit.Write(new AuditEntry(AuditAction.PlatformUserInvited, AuditOutcome.Success, "user", user.Id.ToString(),
                Data: new Dictionary<string, object?> { ["roles"] = new[] { PlatformRole.PlatformSuperAdmin }, ["via"] = "bootstrap" }));
            await db.SaveChangesAsync(t);
            return true;
        }, cancellationToken);

        if (created)
        {
            await email.SendAsync(key, "You're invited to the HomeBell platform console",
                $"Hello {fullName.Trim()},\n\nSet your password within 7 days, then sign in and set up two-factor authentication:\n" +
                $"{options.PlatformWebBaseUrl.TrimEnd('/')}/reset-password?token={Uri.EscapeDataString(token)}\n", cancellationToken);
        }

        return created;
    }
}
