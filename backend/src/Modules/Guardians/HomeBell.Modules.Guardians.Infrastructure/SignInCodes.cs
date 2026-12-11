using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Guardians.Domain;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Guardians.Infrastructure;

public sealed record IssueSignInCodeRequest(string? Kind);

public sealed record SignInCodeDto(Guid Id, string Kind, string State, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset ExpiresAt, DateTimeOffset? UsedAt, string? UsedOnModel);

public sealed record SignInCodeCreatedDto(SignInCodeDto SignInCode, string Url, string? Number, string? Code, DateTimeOffset? CooldownEndsAt);

public sealed record SignInCodeListDto(IReadOnlyList<SignInCodeDto> Items, InvitationClaimDto? Claim);

public sealed record SignInCodeBatchRequest(List<Guid>? GuardianIds);

public sealed record SignInCodeBatchItemDto(Guid GuardianId, string FullName, SignInCodeCreatedDto Created);

public sealed record SignInCodeBatchResultDto(IReadOnlyList<SignInCodeBatchItemDto> Items, IReadOnlyList<Guid> Skipped);

/// <summary>Issues, finds, uses and cancels school sign-in codes (ADR-0021).</summary>
internal sealed class SignInCodes(
    GuardiansDbContext db,
    ITenantContext tenant,
    ITenantDirectory tenants,
    IDeviceTransfers transfers,
    IKeyedHasher hasher,
    GuardianSignInSettings settings,
    ICurrentActor actor,
    IAuditWriter audit,
    IUnitOfWork uow,
    IClock clock) : IGuardianSignInCodes
{
    private const string QrPurpose = "sign-in-qr";
    private const string NumberPurpose = "sign-in-number";
    private const string CodePurpose = "sign-in-code";

    public static SignInCodeDto Dto(GuardianSignInCode c, DateTimeOffset now) =>
        new(c.Id, c.Kind, c.EffectiveState(now), c.CreatedAt, c.CreatedByName, c.ExpiresAt, c.UsedAt, c.UsedOnModel);

    /// <summary>A primary guardian, or an additional guardian who was already approved.</summary>
    public static bool Issuable(Guardian g, DateTimeOffset now) =>
        g.EffectiveState(now) == GuardianState.Active || (g.State == GuardianState.PendingActivation && g.Kind == GuardianKind.Primary);

    /// <summary>New code; the guardian's open codes stop working. The secrets exist only in the returned value.</summary>
    public async Task<SignInCodeCreatedDto> IssueAsync(Guardian g, string kind, CancellationToken ct)
    {
        var cooldown = (await transfers.CooldownsAsync([g.UserId], ct)).GetValueOrDefault(g.UserId)?.NextTransferAllowedAt;
        return await uow.ExecuteAsync(async t =>
        {
            db.JoinUnitOfWork();
            // One issue at a time per guardian: two open codes are never possible.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"sign-in-code:" + g.Id}, 0))", t);
            await CancelOpenAsync(g.Id, t);
            var id = Guid.CreateVersion7();
            var desk = kind == SignInCodeKind.Desk;
            var qr = desk ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_') : null;
            var number = desk ? RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8", CultureInfo.InvariantCulture) : null;
            var code = desk ? null : Licensing.NewCode();
            var now = clock.UtcNow;
            var row = new GuardianSignInCode(id, g.TenantId, g.Id, kind, qr is null ? null : hasher.Hash(QrPurpose, qr),
                number is null ? null : hasher.Hash(NumberPurpose, $"{id}:{number}"), code is null ? null : hasher.Hash(CodePurpose, code),
                actor.Id, actor.DisplayName, now);
            db.SignInCodes.Add(row);
            audit.Write(new AuditEntry(AuditAction.SignInCodeIssued, AuditOutcome.Success, "guardian", g.Id.ToString(),
                Data: new Dictionary<string, object?> { ["kind"] = kind, ["codeId"] = id }, TenantId: g.TenantId));
            await db.SaveChangesAsync(t);
            return new SignInCodeCreatedDto(Dto(row, now), settings.LinkBase + (qr is not null ? "q=" + qr : "c=" + code), number, code, cooldown);
        }, ct);
    }

    /// <summary>Open codes stop working (new code, block, deactivation, changed number). Call inside the caller's unit of work.</summary>
    public Task CancelOpenAsync(Guid guardianId, CancellationToken ct)
    {
        db.JoinUnitOfWork();
        return db.SignInCodes.Where(c => c.GuardianId == guardianId && c.State == SignInCodeState.Open)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.State, SignInCodeState.Revoked), ct);
    }

    public async Task<SignInCodeMatch?> FindAsync(string proof, string secret, string? phone, bool checkPhone, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        secret = Phone.AsciiDigits(secret);
        var hash = proof switch
        {
            SignInCodeProof.Qr => hasher.Hash(QrPurpose, secret),
            SignInCodeProof.Code when IGuardianInvitations.Normalize(secret) is { } n => hasher.Hash(CodePurpose, n),
            _ => null,
        };
        List<(GuardianSignInCode Code, Guardian Guardian)> found;
        using (tenant.CrossTenant("school sign-in code lookup (unauthenticated)"))
        {
            var open = db.SignInCodes.AsNoTracking().Where(c => c.State == SignInCodeState.Open && c.ExpiresAt > now);
            open = proof switch
            {
                SignInCodeProof.Qr => open.Where(c => c.QrHash == hash),
                SignInCodeProof.Code when hash is not null => open.Where(c => c.CodeHash == hash),
                SignInCodeProof.Number when phone is not null => open.Where(c => c.NumberHash != null),
                _ => open.Where(c => false),
            };
            var byNumber = proof == SignInCodeProof.Number;
            var rows = await (from c in open
                              join g in db.Guardians.AsNoTracking() on c.GuardianId equals g.Id
                              where !byNumber || g.Phone == phone
                              select new { c, g }).ToListAsync(cancellationToken);
            found = rows.Select(r => (r.c, r.g)).ToList();
        }

        foreach (var (code, guardian) in found.Where(f => Issuable(f.Guardian, now)))
        {
            var ok = proof switch
            {
                SignInCodeProof.Number => await TryAsync(code, hasher.Hash(NumberPurpose, $"{code.Id}:{secret}"), code.NumberHash!, cancellationToken),
                SignInCodeProof.Code when checkPhone => await TryAsync(code, phone ?? string.Empty, guardian.Phone, cancellationToken),
                _ => true,
            };
            if (ok)
            {
                var name = (await tenants.FindAsync(code.TenantId, cancellationToken))?.Name ?? string.Empty;
                return new SignInCodeMatch(code.Id, code.TenantId, name, guardian.Id, guardian.UserId, code.ExpiresAt);
            }
        }

        return null;
    }

    public async Task<(bool Used, GuardianProfileInfo? Activated)> UseAsync(SignInCodeMatch match, string model, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        using var _ = tenant.Scope(match.TenantId);
        db.JoinUnitOfWork();
        var used = await db.SignInCodes.Where(c => c.Id == match.CodeId && c.State == SignInCodeState.Open && c.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.State, SignInCodeState.Used).SetProperty(c => c.UsedAt, now).SetProperty(c => c.UsedOnModel, model), cancellationToken);
        var g = await db.Guardians.FirstOrDefaultAsync(x => x.Id == match.GuardianId, cancellationToken);
        if (used == 0 || g is null || g.UserId != match.UserId || !Issuable(g, now))
        {
            return (false, null);
        }

        var pending = g.State == GuardianState.PendingActivation;
        g.Activate(now);
        g.LastActiveAt = now; // signing in with this school's code is activity at this school
        audit.Write(new AuditEntry(AuditAction.SignInCodeUsed, AuditOutcome.Success, "guardian", g.Id.ToString(),
            Data: new Dictionary<string, object?> { ["codeId"] = match.CodeId, ["model"] = model }, TenantId: match.TenantId,
            ActorIdOverride: g.UserId, ActorDisplayOverride: g.FullName));
        await db.SaveChangesAsync(cancellationToken);
        return (true, pending ? new GuardianProfileInfo(g.Id, g.TenantId, g.UserId, g.Kind, g.State, g.ValidUntil) : null);
    }

    /// <summary>
    /// Counts the try first, then compares; a right one is taken back. The count is its own statement, outside any
    /// transaction, so an error answer cannot undo it.
    /// </summary>
    private async Task<bool> TryAsync(GuardianSignInCode code, string given, string expected, CancellationToken ct)
    {
        using var _ = tenant.Scope(code.TenantId);
        var row = db.SignInCodes.Where(c => c.Id == code.Id && c.State == SignInCodeState.Open);
        if (await row.Where(c => c.Tries < GuardianSignInCode.MaxWrongTries).ExecuteUpdateAsync(u => u.SetProperty(c => c.Tries, c => c.Tries + 1), ct) == 0)
        {
            return false;
        }

        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected)))
        {
            await row.ExecuteUpdateAsync(u => u.SetProperty(c => c.Tries, c => c.Tries - 1), ct);
            return true;
        }

        await row.Where(c => c.Tries >= GuardianSignInCode.MaxWrongTries).ExecuteUpdateAsync(u => u.SetProperty(c => c.State, SignInCodeState.Locked), ct);
        await audit.WriteImmediatelyAsync(new AuditEntry(AuditAction.SignInCodeFailed, AuditOutcome.Failed, "guardian", code.GuardianId.ToString(),
            Data: new Dictionary<string, object?> { ["codeId"] = code.Id }, TenantId: code.TenantId), ct);
        return false;
    }
}

/// <summary>School side: issue, list, revoke, print letters, decide on a waiting phone.</summary>
internal static class SignInCodeEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var school = endpoints.MapGroup("/v1/t/{tenantId:guid}");
        var one = school.MapGroup("/guardians/{guardianId:guid}");

        one.MapGet("/sign-in-codes", async (Guid guardianId, GuardiansDbContext db, IClock clock, CancellationToken ct) =>
        {
            await Find(db, guardianId, ct);
            var now = clock.UtcNow;
            var codes = await db.SignInCodes.AsNoTracking().Where(c => c.GuardianId == guardianId).OrderByDescending(c => c.CreatedAt).Take(50).ToListAsync(ct);
            var waiting = await db.Invitations.AsNoTracking()
                .FirstOrDefaultAsync(i => i.GuardianId == guardianId && i.State == InvitationState.AwaitingApproval && i.ExpiresAt > now, ct);
            return new SignInCodeListDto(codes.Select(c => SignInCodes.Dto(c, now)).ToList(), InvitationClaimDto.Of(waiting, now));
        }).RequireTenantPermission(P.SchoolGuardiansSignInCodes);

        // No Idempotency-Key: a retry issues a new code and cancels the old one, and secrets are not kept for replay.
        one.MapPost("/sign-in-codes", async (Guid guardianId, IssueSignInCodeRequest b, GuardiansDbContext db, SignInCodes codes, GuardianSignInSettings settings, IClock clock, CancellationToken ct) =>
        {
            settings.Require(GuardianSignInMethod.SchoolCode);
            new Validator().Required("kind", b.Kind).OneOf("kind", b.Kind, SignInCodeKind.All).ThrowIfInvalid();
            var g = await Find(db, guardianId, ct);
            if (!SignInCodes.Issuable(g, clock.UtcNow))
            {
                throw g.State switch
                {
                    GuardianState.Blocked => Problem.Of(ErrorCodes.GuardianBlocked),
                    GuardianState.Deactivated => Problem.Of(ErrorCodes.GuardianDeactivated),
                    _ => Problem.Of(ErrorCodes.Conflict, "This guardian uses the invitation."),
                };
            }

            return Results.Json(await codes.IssueAsync(g, b.Kind!, ct), JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireTenantPermission(P.SchoolGuardiansSignInCodes, isWrite: true);

        one.MapPost("/sign-in-codes/{codeId:guid}/revoke", async (Guid tenantId, Guid guardianId, Guid codeId, GuardiansDbContext db, IAuditWriter audit, IUnitOfWork uow,
            IClock clock, CancellationToken ct) => await uow.ExecuteAsync(async t =>
            {
                var now = clock.UtcNow;
                db.JoinUnitOfWork();
                var mine = db.SignInCodes.Where(x => x.Id == codeId && x.GuardianId == guardianId);
                var done = await mine.Where(x => x.State == SignInCodeState.Open && x.ExpiresAt > now)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.State, SignInCodeState.Revoked), t);
                var row = await mine.AsNoTracking().FirstOrDefaultAsync(t) ?? throw Problem.NotFound();
                if (done == 0)
                {
                    throw Problem.Of(ErrorCodes.Conflict, "This code is not open.");
                }

                audit.Write(new AuditEntry(AuditAction.SignInCodeRevoked, AuditOutcome.Success, "guardian", guardianId.ToString(),
                    Data: new Dictionary<string, object?> { ["codeId"] = codeId }, TenantId: tenantId));
                await db.SaveChangesAsync(t);
                return SignInCodes.Dto(row, now);
            }, ct)).RequireTenantPermission(P.SchoolGuardiansSignInCodes, isWrite: true);

        school.MapPost("/sign-in-codes/batch", async (SignInCodeBatchRequest b, GuardiansDbContext db, SignInCodes codes, GuardianSignInSettings settings, IUnitOfWork uow, IClock clock, CancellationToken ct) =>
        {
            settings.Require(GuardianSignInMethod.SchoolCode);
            new Validator().Required("guardianIds", b.GuardianIds)
                .Must(b.GuardianIds is null || b.GuardianIds.Count is >= 1 and <= 100, "guardianIds", "out_of_range", "Choose 1 to 100 guardians.")
                .ThrowIfInvalid();
            // Same lock order for every caller, so two batches cannot block each other.
            var ids = b.GuardianIds!.Distinct().Order().ToList();
            var result = await uow.ExecuteAsync(async t =>
            {
                var found = await db.Guardians.AsNoTracking().Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, t);
                var items = new List<SignInCodeBatchItemDto>();
                foreach (var id in ids)
                {
                    if (found.TryGetValue(id, out var g) && SignInCodes.Issuable(g, clock.UtcNow))
                    {
                        items.Add(new SignInCodeBatchItemDto(id, g.FullName, await codes.IssueAsync(g, SignInCodeKind.Link, t)));
                    }
                }

                return new SignInCodeBatchResultDto(items, ids.Except(items.Select(i => i.GuardianId)).ToList());
            }, ct);
            return Results.Json(result, JsonDefaults.Options, statusCode: StatusCodes.Status201Created);
        }).RequireTenantPermission(P.SchoolGuardiansSignInCodes, isWrite: true);

        one.MapPost("/phone-approval", async (Guid guardianId, PhoneApprovalRequest b, GuardiansDbContext db, InvitationClaims claims, CancellationToken ct) =>
        {
            var g = await Find(db, guardianId, ct);
            await claims.DecideAsync(g.Id, g.TenantId, b, ownerMustBeActive: false, ct);
            return Results.NoContent();
        }).RequireTenantPermission(P.SchoolGuardiansSignInCodes, isWrite: true);

        endpoints.MapPost("/v1/me/guardians/{guardianId:guid}/phone-approval", async (Guid guardianId, PhoneApprovalRequest b, ICurrentActor actor, Licensing licensing,
            GuardiansDbContext db, ITenantContext tenant, InvitationClaims claims, CancellationToken ct) =>
        {
            var (managed, _) = await licensing.ManagedAsync(actor.Id!.Value, guardianId, ct);
            db.ChangeTracker.Clear(); // read again under the lock
            await claims.DecideAsync(managed.Id, managed.TenantId, b, ownerMustBeActive: true, ct);
            using var _scope = tenant.Scope(managed.TenantId);
            return (await licensing.ViewsAsync(managed.TenantId, [await Find(db, guardianId, ct)], ct))[0];
        }).RequireGuardian();
    }

    private static async Task<Guardian> Find(GuardiansDbContext db, Guid id, CancellationToken ct) =>
        await db.Guardians.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw Problem.NotFound();
}
