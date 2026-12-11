using System.Globalization;
using System.Text;
using HomeBell.BuildingBlocks.Application;
using HomeBell.BuildingBlocks.Domain.Contract;
using HomeBell.BuildingBlocks.Infrastructure;
using HomeBell.BuildingBlocks.Infrastructure.Http;
using HomeBell.BuildingBlocks.Infrastructure.Security;
using HomeBell.Modules.Dismissal.Domain;
using HomeBell.Modules.Guardians.Contracts;
using HomeBell.Modules.Identity.Contracts;
using HomeBell.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using P = HomeBell.BuildingBlocks.Domain.Contract.Permission;

namespace HomeBell.Modules.Dismissal.Infrastructure;

public sealed record PickupReportRowDto(Guid RequestId, DateOnly QueueDate, string StudentName, string ClassName, string GuardianName, string GuardianKind,
    string State, DateTimeOffset RequestedAt, DateTimeOffset? SentOutAt, DateTimeOffset? AcknowledgedAt, double? MinutesToAcknowledge, string? Resolution);

public sealed record PickupReportTotalsDto(int Requests, int Acknowledged, int Cancelled, int Exceptions, int Resolved, double? MedianMinutesToAcknowledge);

public sealed record PickupReportPageDto(IReadOnlyList<PickupReportRowDto> Items, PickupReportTotalsDto Totals, string? NextCursor, int Limit);

public sealed record GuardianActivityRowDto(Guid GuardianId, string FullName, string Kind, string State, int Requests, int Acknowledged, int Unresolved, DateTimeOffset? LastActiveAt);

public sealed record UsageDayDto(DateOnly Date, int Requests, int Acknowledged, int Exceptions, int ActiveGuardians, int OtpSent);

public sealed record TransferDeviceDto(Guid DeviceId, string Platform, string Model, string State, DateTimeOffset ActivatedAt, DateTimeOffset? LastSeenAt)
{
    public static TransferDeviceDto From(DeviceSummaryInfo d) => new(d.DeviceId, d.Platform, d.Model, d.State, d.ActivatedAt, d.LastSeenAt);
}

public sealed record TransferRecordDto(Guid Id, TransferDeviceDto? FromDevice, TransferDeviceDto ToDevice, DateTimeOffset At, bool ViaOverride, bool Suspicious)
{
    public static TransferRecordDto From(DeviceTransferInfo t) =>
        new(t.Id, t.FromDevice is null ? null : TransferDeviceDto.From(t.FromDevice), TransferDeviceDto.From(t.ToDevice), t.At, t.ViaOverride, t.Suspicious);
}

public sealed record DeviceTransferReportRowDto(Guid GuardianId, string GuardianName, TransferRecordDto Transfer);

public sealed record UsageReportDto(DateOnly From, DateOnly To, IReadOnlyList<UsageDayDto> Days);

/// <summary>
/// School reports (/v1/t/{tenantId}/reports/*), same rules as the mock (packages/mocks/src/http/school.ts).
/// Dates are tenant-local queue dates, both bounds inclusive. <c>format=csv</c> needs the
/// <c>school.reports.export</c> permission and the <c>reports.export</c> feature.
/// </summary>
internal static class ReportEndpoints
{
    private const int MaxRangeDays = 366;
    private const int MaxUsageDays = 92;

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var r = endpoints.MapGroup("/v1/t/{tenantId:guid}/reports");

        r.MapGet("/pickups", async (Guid tenantId, DateOnly? from, DateOnly? to, Guid? classId, string? state, Guid? guardianId, string? format, string? cursor, int? limit,
            DismissalDbContext db, ITenantDirectory tenants, IClock clock, TenantAccessHolder access, IEntitlements entitlements, CancellationToken ct) =>
        {
            var csv = await CsvAsync(format, tenantId, access, entitlements, ct);
            var query = Range(db.Pickups.AsNoTracking(), from, to, await QueueEndpoints.TodayAsync(tenants, tenantId, clock, ct));
            if (classId is { } c)
            {
                query = query.Where(p => p.ClassId == c);
            }

            if (!string.IsNullOrEmpty(state))
            {
                query = query.Where(p => p.State == state);
            }

            if (guardianId is { } g)
            {
                query = query.Where(p => p.GuardianId == g);
            }

            return await PickupReportAsync(query, csv, "pickups", cursor, limit, ct);
        }).RequireTenantPermission(P.SchoolReportsRead);

        r.MapGet("/unresolved", async (Guid tenantId, DateOnly? from, DateOnly? to, bool? includeResolved, string? format, string? cursor, int? limit,
            DismissalDbContext db, ITenantDirectory tenants, IClock clock, TenantAccessHolder access, IEntitlements entitlements, CancellationToken ct) =>
        {
            var csv = await CsvAsync(format, tenantId, access, entitlements, ct);
            var query = Range(db.Pickups.AsNoTracking(), from, to, await QueueEndpoints.TodayAsync(tenants, tenantId, clock, ct));
            query = includeResolved ?? true
                ? query.Where(p => p.State == PickupRequestState.Exception || p.State == PickupRequestState.Resolved)
                : query.Where(p => p.State == PickupRequestState.Exception);
            return await PickupReportAsync(query, csv, "unresolved", cursor, limit, ct);
        }).RequireTenantPermission(P.SchoolReportsRead);

        r.MapGet("/guardian-activity", async (Guid tenantId, DateOnly? from, DateOnly? to, string? kind, string? format, string? cursor, int? limit,
            DismissalDbContext db, IGuardianRoster roster, ITenantDirectory tenants, IClock clock, TenantAccessHolder access, IEntitlements entitlements, CancellationToken ct) =>
        {
            var csv = await CsvAsync(format, tenantId, access, entitlements, ct);
            var guardians = await roster.ListAsync(tenantId, kind, ct);
            var counts = (await Range(db.Pickups.AsNoTracking(), from, to, await QueueEndpoints.TodayAsync(tenants, tenantId, clock, ct))
                    .GroupBy(p => p.GuardianId)
                    .Select(x => new
                    {
                        GuardianId = x.Key,
                        Requests = x.Count(),
                        Acknowledged = x.Count(p => p.State == PickupRequestState.Acknowledged),
                        Unresolved = x.Count(p => p.State == PickupRequestState.Exception),
                    })
                    .ToListAsync(ct))
                .ToDictionary(x => x.GuardianId);
            // "Last active" is all-time (not limited to the report's dates): the later of the last sign-in and the last pickup request.
            var lastPickups = await db.Pickups.AsNoTracking().GroupBy(p => p.GuardianId)
                .Select(x => new { GuardianId = x.Key, Last = x.Max(p => p.RequestedAt) })
                .ToDictionaryAsync(x => x.GuardianId, x => x.Last, ct);
            DateTimeOffset? LastActive(GuardianRosterEntry g) =>
                lastPickups.TryGetValue(g.GuardianId, out var p) && (g.LastActiveAt is null || p > g.LastActiveAt) ? p : g.LastActiveAt;
            var rows = guardians
                .Select(g => counts.TryGetValue(g.GuardianId, out var n)
                    ? new GuardianActivityRowDto(g.GuardianId, g.FullName, g.Kind, g.State, n.Requests, n.Acknowledged, n.Unresolved, LastActive(g))
                    : new GuardianActivityRowDto(g.GuardianId, g.FullName, g.Kind, g.State, 0, 0, 0, LastActive(g)))
                .OrderByDescending(x => x.Requests).ThenBy(x => x.FullName, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.GuardianId)
                .ToList();
            if (csv)
            {
                return Csv("guardian-activity.csv", ["fullName", "kind", "state", "requests", "acknowledged", "unresolved", "lastActiveAt"],
                    rows.Select(x => new object?[] { x.FullName, x.Kind, x.State, x.Requests, x.Acknowledged, x.Unresolved, x.LastActiveAt }));
            }

            var take = Paging.Limit(limit);
            var skip = Paging.Offset(cursor);
            return Results.Json(new Page<GuardianActivityRowDto>(rows.Skip(skip).Take(take).ToList(), Paging.Next(skip, take, rows.Count - skip), take), JsonDefaults.Options);
        }).RequireTenantPermission(P.SchoolReportsRead);

        r.MapGet("/device-transfers", async (Guid tenantId, DateOnly? from, DateOnly? to, bool? suspiciousOnly, string? format, string? cursor, int? limit,
            IGuardianRoster roster, IDeviceTransfers transfers, ITenantDirectory tenants, IClock clock, TenantAccessHolder access, IEntitlements entitlements, CancellationToken ct) =>
        {
            var csv = await CsvAsync(format, tenantId, access, entitlements, ct);
            var tz = (await tenants.FindAsync(tenantId, ct))?.Timezone;
            var (start, end) = Window(from, to, TenantTime.Today(tz, clock.UtcNow));

            // Transfers are account-wide (one device per user); a school sees its own guardians' transfers.
            var guardians = (await roster.ListAsync(tenantId, null, ct)).GroupBy(g => g.UserId).ToDictionary(g => g.Key, g => g.First());
            var (fromAt, toAt) = (TenantTime.ToInstant(tz, start, TimeOnly.MinValue), TenantTime.ToInstant(tz, end.AddDays(1), TimeOnly.MinValue).AddTicks(-1));
            DeviceTransferReportRowDto Row(DeviceTransferInfo t) => new(guardians[t.UserId].GuardianId, guardians[t.UserId].FullName, TransferRecordDto.From(t));
            if (csv)
            {
                // The export is the whole window (capped at 5000 rows).
                var rows = (await transfers.ForUsersAsync(guardians.Keys.ToList(), fromAt, toAt, suspiciousOnly ?? false, ct)).Select(Row).ToList();
                return Csv("device-transfers.csv", ["guardianName", "at", "fromDevice", "toDevice", "viaOverride", "suspicious"],
                    rows.Select(x => new object?[]
                    {
                        x.GuardianName, x.Transfer.At,
                        x.Transfer.FromDevice is { } fd ? $"{fd.Platform} {fd.Model}" : null,
                        $"{x.Transfer.ToDevice.Platform} {x.Transfer.ToDevice.Model}",
                        x.Transfer.ViaOverride, x.Transfer.Suspicious,
                    }));
            }

            var take = Paging.Limit(limit);
            var skip = Paging.Offset(cursor);
            var page = await transfers.PageAsync(guardians.Keys.ToList(), fromAt, toAt, suspiciousOnly ?? false, skip, take + 1, ct);
            return Results.Json(new Page<DeviceTransferReportRowDto>(page.Take(take).Select(Row).ToList(), Paging.Next(skip, take, page.Count), take), JsonDefaults.Options);
        }).RequireTenantPermission(P.SchoolReportsRead);

        r.MapGet("/usage", async (Guid tenantId, DateOnly? from, DateOnly? to, string? format,
            DismissalDbContext db, IGuardianRoster roster, IOtpUsage otp, ITenantDirectory tenants, IClock clock, TenantAccessHolder access, IEntitlements entitlements,
            CancellationToken ct) =>
        {
            var csv = await CsvAsync(format, tenantId, access, entitlements, ct);
            var today = await QueueEndpoints.TodayAsync(tenants, tenantId, clock, ct);
            var end = to ?? today;
            var start = from ?? new DateOnly(end.Year, end.Month, 1);
            if (start > end)
            {
                throw RangeProblem("from must be on or before to.");
            }

            if (end.DayNumber - start.DayNumber + 1 > MaxUsageDays)
            {
                throw RangeProblem($"The usage report covers at most {MaxUsageDays} days.");
            }

            var byDay = (await db.Pickups.AsNoTracking()
                    .Where(p => p.QueueDate >= start && p.QueueDate <= end)
                    .Select(p => new { p.QueueDate, p.State, p.GuardianId })
                    .ToListAsync(ct))
                .ToLookup(p => p.QueueDate);

            // OTP sends to this school's guardians' phones, by school-local day. A guardian in two schools counts in both.
            var tz = (await tenants.FindAsync(tenantId, ct))?.Timezone;
            var userIds = (await roster.ListAsync(tenantId, null, ct)).Select(g => g.UserId).ToList();
            var otpByDay = (await otp.SendTimesAsync(userIds, TenantTime.ToInstant(tz, start, TimeOnly.MinValue), TenantTime.ToInstant(tz, end.AddDays(1), TimeOnly.MinValue), ct))
                .GroupBy(at => TenantTime.Local(tz, at).Date)
                .ToDictionary(x => x.Key, x => x.Count());
            var days = new List<UsageDayDto>();
            for (var d = start; d <= end; d = d.AddDays(1))
            {
                var ps = byDay[d].ToList();
                days.Add(new UsageDayDto(d, ps.Count,
                    ps.Count(p => p.State == PickupRequestState.Acknowledged),
                    ps.Count(p => p.State is PickupRequestState.Exception or PickupRequestState.Resolved),
                    ps.Select(p => p.GuardianId).Distinct().Count(), otpByDay.GetValueOrDefault(d)));
            }

            if (csv)
            {
                return Csv("usage.csv", ["date", "requests", "acknowledged", "exceptions", "activeGuardians", "otpSent"],
                    days.Select(x => new object?[] { x.Date, x.Requests, x.Acknowledged, x.Exceptions, x.ActiveGuardians, x.OtpSent }));
            }

            return Results.Json(new UsageReportDto(start, end, days), JsonDefaults.Options);
        }).RequireTenantPermission(P.SchoolReportsRead);
    }

    /// <summary>
    /// Inclusive queue-date window of at most <see cref="MaxRangeDays"/> days. A missing bound is filled so the
    /// window stays capped: no bounds = the year up to today; only <c>from</c> = a year from it; only <c>to</c> =
    /// the year before it. Reports load the window into memory (SQL paging and totals: Phase 7 performance).
    /// </summary>
    private static IQueryable<PickupRequest> Range(IQueryable<PickupRequest> query, DateOnly? from, DateOnly? to, DateOnly today)
    {
        var (start, end) = Window(from, to, today);
        return query.Where(p => p.QueueDate >= start && p.QueueDate <= end);
    }

    private static (DateOnly Start, DateOnly End) Window(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? (from is { } f0 ? f0.AddDays(MaxRangeDays - 1) : today);
        var start = from ?? end.AddDays(-(MaxRangeDays - 1));
        if (start > end)
        {
            throw RangeProblem("from must be on or before to.");
        }

        if (end.DayNumber - start.DayNumber + 1 > MaxRangeDays)
        {
            throw RangeProblem($"A report covers at most {MaxRangeDays} days.");
        }

        return (start, end);
    }

    private static ApiProblemException RangeProblem(string message) =>
        new(ErrorCodes.ValidationFailed, message, errors: [new FieldError("to", "invalid_range", message)]);

    private static async Task<bool> CsvAsync(string? format, Guid tenantId, TenantAccessHolder access, IEntitlements entitlements, CancellationToken ct)
    {
        switch (format)
        {
            case null or "" or "json":
                return false;
            case "csv":
                if (access.Access?.Permissions.Contains(P.SchoolReportsExport) != true)
                {
                    throw Problem.Forbidden("Exporting reports needs the reports export permission.");
                }

                if (!await entitlements.HasFeatureAsync(tenantId, FeatureKey.ReportsExport, ct))
                {
                    throw Problem.Of(ErrorCodes.FeatureNotEntitled, meta: new Dictionary<string, object?> { ["feature"] = FeatureKey.ReportsExport });
                }

                return true;
            default:
                throw new ApiProblemException(ErrorCodes.ValidationFailed, "format must be json or csv.",
                    errors: [new FieldError("format", "invalid_enum", "format must be json or csv.")]);
        }
    }

    private static async Task<IResult> PickupReportAsync(IQueryable<PickupRequest> query, bool csv, string name, string? cursor, int? limit, CancellationToken ct)
    {
        var rows = await query.OrderByDescending(p => p.RequestedAt).ThenByDescending(p => p.Id).ToListAsync(ct);
        var mapped = rows.Select(Row).ToList();
        if (csv)
        {
            return Csv($"{name}.csv",
                ["queueDate", "studentName", "className", "guardianName", "guardianKind", "state", "requestedAt", "sentOutAt", "acknowledgedAt", "minutesToAcknowledge", "resolution"],
                mapped.Select(x => new object?[] { x.QueueDate, x.StudentName, x.ClassName, x.GuardianName, x.GuardianKind, x.State, x.RequestedAt, x.SentOutAt, x.AcknowledgedAt, x.MinutesToAcknowledge, x.Resolution }));
        }

        var acks = mapped.Where(x => x.MinutesToAcknowledge is not null).Select(x => x.MinutesToAcknowledge!.Value).Order().ToList();
        var totals = new PickupReportTotalsDto(rows.Count,
            rows.Count(p => p.State == PickupRequestState.Acknowledged),
            rows.Count(p => p.State == PickupRequestState.Cancelled),
            rows.Count(p => p.State == PickupRequestState.Exception),
            rows.Count(p => p.State == PickupRequestState.Resolved),
            acks.Count == 0 ? null : acks[acks.Count / 2]);
        var take = Paging.Limit(limit);
        var skip = Paging.Offset(cursor);
        return Results.Json(new PickupReportPageDto(mapped.Skip(skip).Take(take).ToList(), totals, Paging.Next(skip, take, mapped.Count - skip), take), JsonDefaults.Options);
    }

    private static PickupReportRowDto Row(PickupRequest p) => new(p.Id, p.QueueDate,
        $"{p.StudentFirstName} {p.StudentLastName}", p.SectionName is null ? p.ClassName : $"{p.ClassName} {p.SectionName}",
        p.GuardianName, p.GuardianKind, p.State, p.RequestedAt, p.SentOutAt, p.AcknowledgedAt,
        p.AcknowledgedAt is { } a ? Math.Round((a - p.RequestedAt).TotalMinutes, 1) : null,
        p.Resolution);

    /// <summary>RFC 4180 CSV. Cells starting with = + - @ are prefixed with ' so spreadsheets do not run them as formulas.</summary>
    private static IResult Csv(string fileName, string[] header, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', header).Append("\r\n");
        foreach (var row in rows)
        {
            sb.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        return new CsvResult(Results.Text(sb.ToString(), "text/csv; charset=utf-8", Encoding.UTF8, StatusCodes.Status200OK), fileName);
    }

    private static string Cell(object? value)
    {
        var s = value switch
        {
            null => string.Empty,
            DateTimeOffset d => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        if (value is string && s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            s = "'" + s;
        }

        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{s.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : s;
    }

    /// <summary>Adds Content-Disposition so browsers save the export under a sensible name.</summary>
    private sealed class CsvResult(IResult inner, string fileName) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
            return inner.ExecuteAsync(httpContext);
        }
    }
}
