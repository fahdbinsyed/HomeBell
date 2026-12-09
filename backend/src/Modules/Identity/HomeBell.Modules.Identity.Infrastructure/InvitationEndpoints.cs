using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HomeBell.Modules.Identity.Infrastructure;

public sealed record InvitationLookupRequest(string? Code);

public sealed record InvitationOtpRequest(string? Code, string? Phone);

public sealed record InvitationRedeemRequest(Guid? ChallengeId, string? OtpCode, DeviceInfoDto? Device, string? FullName, string? TermsVersion);

public sealed record InvitationValidityDto(string Mode, DateTimeOffset? ValidFrom, DateTimeOffset? ValidUntil, int? DurationDays);

public sealed record InvitationPreviewDto(Guid InvitationId, string TenantName, string InviterFirstName, string MaskedPhone, IReadOnlyList<string> StudentFirstNames,
    string Relationship, InvitationValidityDto Validity, DateTimeOffset ExpiresAt);

/// <summary>
/// Additional-guardian invitation redemption (unauthenticated, rate limited): look up the code, send the OTP
/// to the invited number only, verify and sign in (ADR-0005, 03-identity §5).
/// </summary>
internal static class InvitationEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var inv = endpoints.MapGroup("/v1/invitations").RequireRateLimiting("auth");

        inv.MapPost("/lookup", async (InvitationLookupRequest b, HttpRequest http, IGuardianInvitations invitations, IKeyedHasher hasher, CancellationToken ct) =>
        {
            IdentityModule.RequiredDeviceId(http);
            var info = await FindAsync(b.Code, invitations, hasher, ct);
            GuardianOtpService.ThrowIfNotPending(info.State);
            return new InvitationPreviewDto(info.InvitationId, info.TenantName, info.InviterFirstName, Phone.Mask(info.Phone), info.StudentFirstNames, info.Relationship,
                new InvitationValidityDto(info.ValidityMode, null, info.ValidUntil, info.DurationDays), info.ExpiresAt);
        });

        inv.MapPost("/{invitationId:guid}/otp", async (Guid invitationId, InvitationOtpRequest b, HttpRequest http, IGuardianInvitations invitations, IKeyedHasher hasher,
            GuardianOtpService otp, GuardianSignInSettings signIn, CancellationToken ct) =>
        {
            signIn.Require(GuardianSignInMethod.Otp);
            var device = IdentityModule.RequiredDeviceId(http);
            new Validator()
                .Required("code", b.Code)
                .Required("phone", b.Phone).Pattern("phone", b.Phone, Phone.E164(), "phone must be E.164, e.g. +15551234567.")
                .ThrowIfInvalid();
            // The code proves possession; it must belong to this invitation.
            var info = await FindAsync(b.Code, invitations, hasher, ct);
            if (info.InvitationId != invitationId)
            {
                throw Problem.NotFound();
            }

            GuardianOtpService.ThrowIfNotPending(info.State);
            if (b.Phone != info.Phone)
            {
                throw Problem.Of(ErrorCodes.InvitationPhoneMismatch);
            }

            return Results.Json(await otp.SendForInvitationAsync(info.Phone, invitationId, device, ct), JsonDefaults.Options, statusCode: StatusCodes.Status202Accepted);
        });

        // Not replayed through Idempotency-Key on purpose: the response holds session tokens, which must not be kept in Redis.
        // A retry after success gets INVITATION_ALREADY_USED.
        inv.MapPost("/{invitationId:guid}/redeem", (Guid invitationId, InvitationRedeemRequest b, HttpRequest http, IGuardianInvitations invitations,
            GuardianOtpService otp, TermsOptions terms, CancellationToken ct) =>
            otp.RedeemInvitationAsync(invitationId, b, IdentityModule.RequiredDeviceId(http), invitations, terms, ct));
    }

    private static async Task<GuardianInvitationInfo> FindAsync(string? code, IGuardianInvitations invitations, IKeyedHasher hasher, CancellationToken ct)
    {
        var normalized = IGuardianInvitations.Normalize(code) ?? throw Problem.Of(ErrorCodes.InvitationNotFound);
        return await invitations.FindByCodeHashAsync(hasher.Hash(IGuardianInvitations.CodeHashPurpose, normalized), ct) ?? throw Problem.Of(ErrorCodes.InvitationNotFound);
    }
}
