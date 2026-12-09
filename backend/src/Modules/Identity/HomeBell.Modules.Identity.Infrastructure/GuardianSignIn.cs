using System.Text.Json;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Identity.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HomeBell.Modules.Identity.Infrastructure;

/// <summary>The last step of every guardian sign-in (OTP, school code, approved claim): the one-device rule and the session.</summary>
public sealed class GuardianSignInService(
    IdentityDbContext db,
    SessionService sessions,
    MeBuilder me,
    IDataProtectionProvider protection,
    IAuditWriter audit)
{
    internal static void ValidateDevice(DeviceInfoDto device) =>
        new Validator()
            .Required("device.platform", device.Platform).OneOf("device.platform", device.Platform, DevicePlatform.All)
            .Required("device.model", device.Model).MaxLength("device.model", device.Model, 100)
            .Required("device.osVersion", device.OsVersion).MaxLength("device.osVersion", device.OsVersion, 50)
            .Required("device.appVersion", device.AppVersion).MaxLength("device.appVersion", device.AppVersion, 50)
            .ThrowIfInvalid();

    /// <summary>After a verified OTP or school code: register the device (or report device_conflict) and issue a full guardian session.</summary>
    /// <param name="onlyTenantId">The sign-in is only good for an account with no profile in another school (ADR-0021); checked again when the conflict token is used.</param>
    public async Task<object> SignInAsync(UserAccount user, Guid deviceInstallId, DeviceInfoDto device, IReadOnlyList<GuardianProfileInfo> profiles,
        IReadOnlyList<GuardianProfileInfo> activated, DateTimeOffset now, CancellationToken t, Guid? onlyTenantId = null)
    {
        // One active device per account (ADR-0010): another active install → device_conflict.
        var active = await db.Devices.FirstOrDefaultAsync(d => d.UserId == user.Id && d.State == DeviceState.Active, t);
        if (active is not null && active.InstallId != deviceInstallId)
        {
            await db.SaveChangesAsync(t);
            return new OtpVerifyDeviceConflict(await ConflictAsync(user, active, deviceInstallId, device, profiles, onlyTenantId, now, t));
        }

        if (active is null)
        {
            active = new DeviceRegistration(Guid.CreateVersion7(), user.Id, deviceInstallId, device.Platform!, device.Model!, device.OsVersion!, device.AppVersion!, now);
            db.Devices.Add(active);
            audit.Write(new AuditEntry(AuditAction.DeviceRegistered, AuditOutcome.Success, "device", active.Id.ToString(),
                Data: new Dictionary<string, object?> { ["platform"] = device.Platform, ["model"] = device.Model }, ActorIdOverride: user.Id, ActorDisplayOverride: user.FullName));
        }
        else
        {
            active.Seen(now, device.AppVersion!, device.OsVersion!);
        }

        user.RecordLogin(now);
        audit.Write(new AuditEntry(AuditAction.AuthLogin, AuditOutcome.Success, "user", user.Id.ToString(),
            Data: new Dictionary<string, object?> { ["kind"] = SessionKind.Guardian, ["activatedProfiles"] = activated.Count }, ActorIdOverride: user.Id, ActorDisplayOverride: user.FullName));
        var (session, tokens) = await sessions.IssueAsync(user, SessionKind.Guardian, SessionScope.Full, deviceInstallId, t);
        return new OtpVerifyAuthenticated(tokens, await me.BuildAsync(user, session, t), await me.SummariesAsync(activated, t));
    }

    private async Task<DeviceConflictDto> ConflictAsync(UserAccount user, DeviceRegistration active, Guid newInstall, DeviceInfoDto device, IReadOnlyList<GuardianProfileInfo> profiles, Guid? onlyTenantId, DateTimeOffset now, CancellationToken ct)
    {
        var expires = now.AddMinutes(5);
        var payload = JsonSerializer.Serialize(new DeviceConflictToken(user.Id, newInstall, device.Platform!, device.Model!, device.OsVersion!, device.AppVersion!, IdentityCrypto.NewToken(), onlyTenantId));
        var token = protection.CreateProtector(DeviceConflictToken.Purpose).ToTimeLimitedDataProtector().Protect(payload, expires);
        var (cooldownEndsAt, open) = await DeviceTransferService.CooldownStateAsync(db, user.Id, now, ct);
        var canPurchase = profiles.Any(p => p.Kind == GuardianKind.Primary && p.State == GuardianState.Active);
        return new DeviceConflictDto(
            token,
            expires,
            new DeviceSummaryDto(active.Id, active.Platform, active.Model, active.State, active.ActivatedAt, active.LastSeenAt),
            new DeviceConflictTransferDto(cooldownEndsAt is null || open is not null, cooldownEndsAt, open is not null),
            new DeviceConflictPurchaseDto(canPurchase));
    }
}
