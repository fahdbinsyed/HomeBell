using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBell.IntegrationTests.Infrastructure;
using HomeBell.Modules.Dismissal.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBell.IntegrationTests;

/// <summary>Phase 4: pickup lifecycle, live queue, catch-up, displays, timeouts and realtime (06-state-machines §1, 04-realtime).</summary>
public sealed class PickupTests(ApiFactory factory)
{
    private sealed record Setup(TestSchool School, Guid ClassId, Guid StudentId, ApiClient Guardian) : IDisposable
    {
        public void Dispose()
        {
            School.Admin.Dispose();
            Guardian.Dispose();
        }
    }

    /// <summary>A school open for pickup all day with the sent-out step on, one child, and that child's guardian signed in.</summary>
    private async Task<Setup> SetupAsync(bool sentOutStep = true, Action<JsonNode>? settings = null, string first = "Amira")
    {
        var school = await SchoolTestData.NewSchoolAsync(factory);
        using (var http = factory.CreateClient())
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", school.Admin.BearerToken);
            var s = JsonNode.Parse(await (await http.GetAsync(school.P("/settings"))).Content.ReadAsStringAsync())!;
            s["dismissal"]!["windows"] = new JsonArray(Enumerable.Range(1, 7).Select(d => (JsonNode)new JsonObject { ["dayOfWeek"] = d, ["opensAt"] = "00:00", ["closesAt"] = "23:59" }).ToArray());
            s["dismissal"]!["sentOutStepEnabled"] = sentOutStep;
            s["dismissal"]!["timeouts"]!["endOfDayTime"] = "23:59";
            settings?.Invoke(s);
            Assert.Equal(200, (await school.Admin.SendAsync(HttpMethod.Put, "/v1/t/{tenantId}/settings", school.P("/settings"), s, null)).Status);
        }

        var phone = TestData.NewPhone();
        var classId = await SchoolTestData.ClassAsync(school);
        var student = await SchoolTestData.StudentAsync(school, classId, first, phone);
        var (guardian, verify) = await TestData.GuardianSignInAsync(factory, phone);
        Assert.Equal("authenticated", verify["outcome"].GetString());
        return new Setup(school, classId, student.GetProperty("id").GetGuid(), guardian);
    }

    private static Task<ApiResponse> RequestAsync(Setup s, string? key = null, params Guid[] students) =>
        s.Guardian.PostAsync("/v1/me/pickup-requests", new { tenantId = s.School.TenantId, studentIds = students.Length > 0 ? students : [s.StudentId] }, headers: PlatformTestData.Idem(key));

    private async Task<int> SweepAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPickupTimeoutSweep>().SweepAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Request_dispatch_acknowledge_with_queue_history_and_catch_up()
    {
        using var s = await SetupAsync();
        var key = $"pickup-{Guid.NewGuid()}";
        var created = await RequestAsync(s, key);
        Assert.Equal(201, created.Status);
        var request = created["created"][0];
        var id = request.GetProperty("id").GetGuid();
        Assert.Equal("requested", request.GetProperty("state").GetString());
        Assert.Equal(1, request.GetProperty("position").GetInt32());
        Assert.True(request.GetProperty("canCancel").GetBoolean());

        // Same key → stored response replayed; new key → duplicate of the open request.
        var replay = await RequestAsync(s, key);
        Assert.Equal(201, replay.Status);
        Assert.Equal(id, replay["created"][0].GetProperty("id").GetGuid());
        var dup = await RequestAsync(s);
        Assert.Equal(409, dup.Status);
        Assert.Equal("DUPLICATE_ACTIVE_REQUEST", dup.Code);
        Assert.Equal(id, dup["meta"].GetProperty("existingRequestId").GetGuid());

        var children = await s.Guardian.GetAsync("/v1/me/children");
        Assert.Equal(id, children["items"][0].GetProperty("activeRequest").GetProperty("id").GetGuid());

        // Staff queue.
        var queue = await s.School.Admin.GetAsync("/v1/t/{tenantId}/queue", s.School.P("/queue"));
        Assert.Equal(200, queue.Status);
        Assert.True(queue["sentOutStepEnabled"].GetBoolean());
        var item = Assert.Single(queue["items"].EnumerateArray());
        Assert.Equal("Amira", item.GetProperty("student").GetProperty("firstName").GetString());
        Assert.Equal(1, queue["seq"].GetInt64());

        var sent = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, s.School.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem());
        Assert.Equal(200, sent.Status);
        Assert.Equal("sent_out", sent["state"].GetString());
        Assert.Equal("user", sent["sentOutBy"].GetProperty("type").GetString());

        // The guardian can no longer cancel, but can confirm.
        var cancel = await s.Guardian.PostAsync("/v1/me/pickup-requests/{requestId}/cancel", new { }, $"/v1/me/pickup-requests/{id}/cancel");
        Assert.Equal("INVALID_PICKUP_TRANSITION", cancel.Code);
        var notes = await s.Guardian.GetAsync("/v1/me/notifications");
        Assert.Contains(notes["items"].EnumerateArray(), n => n.GetProperty("title").GetString() == "Amira is on the way");

        var ack = await s.Guardian.PostAsync("/v1/me/pickup-requests/{requestId}/acknowledge", null, $"/v1/me/pickup-requests/{id}/acknowledge", PlatformTestData.Idem());
        Assert.Equal(200, ack.Status);
        Assert.Equal("acknowledged", ack["state"].GetString());
        Assert.False(ack["canAcknowledge"].GetBoolean());

        var detail = await s.School.Admin.GetAsync("/v1/t/{tenantId}/pickup-requests/{requestId}", s.School.P($"/pickup-requests/{id}"));
        Assert.Equal(["requested", "sent_out", "acknowledged"], detail["history"].EnumerateArray().Select(h => h.GetProperty("toState").GetString()).ToArray());
        Assert.True(detail["acknowledgment"].GetProperty("viaSentOut").GetBoolean());

        var events = await s.School.Admin.GetAsync("/v1/t/{tenantId}/queue/events", s.School.P("/queue/events?afterSeq=1"));
        Assert.Equal(200, events.Status);
        Assert.Equal([2L, 3L], events["events"].EnumerateArray().Select(e => e.GetProperty("seq").GetInt64()).ToArray());
        Assert.Equal("acknowledged", events["events"][1].GetProperty("data").GetProperty("item").GetProperty("state").GetString());
        Assert.Equal(3, events["latestSeq"].GetInt64());

        var overview = await s.School.Admin.GetAsync("/v1/t/{tenantId}/overview", s.School.P("/overview"));
        Assert.Equal(1, overview["requests"].GetProperty("acknowledged").GetInt32());

        var history = await s.Guardian.GetAsync("/v1/me/pickup-requests");
        Assert.Equal(id, Assert.Single(history["items"].EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Rules_sent_out_disabled_cancel_resolve_and_other_schools()
    {
        using var s = await SetupAsync(sentOutStep: false);
        var created = await RequestAsync(s);
        var id = created["created"][0].GetProperty("id").GetGuid();

        var sent = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, s.School.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem());
        Assert.Equal("SENT_OUT_STEP_DISABLED", sent.Code);

        var resolve = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/resolve", new { resolution = "other", note = "n/a" }, s.School.P($"/pickup-requests/{id}/resolve"));
        Assert.Equal("INVALID_PICKUP_TRANSITION", resolve.Code);

        var noReason = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/cancel", new { reason = "" }, s.School.P($"/pickup-requests/{id}/cancel"));
        Assert.Equal("VALIDATION_FAILED", noReason.Code);
        var cancelled = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/cancel", new { reason = "Parent phoned the office" }, s.School.P($"/pickup-requests/{id}/cancel"));
        Assert.Equal("cancelled", cancelled["state"].GetString());
        var again = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/cancel", new { reason = "twice" }, s.School.P($"/pickup-requests/{id}/cancel"));
        Assert.Equal("PICKUP_REQUEST_CLOSED", again.Code);
        var ack = await s.Guardian.PostAsync("/v1/me/pickup-requests/{requestId}/acknowledge", null, $"/v1/me/pickup-requests/{id}/acknowledge", PlatformTestData.Idem());
        Assert.Equal("PICKUP_REQUEST_CLOSED", ack.Code);

        // A closed request frees the child for a new one today.
        Assert.Equal(201, (await RequestAsync(s)).Status);

        // Another school's staff cannot see it; a guardian cannot request for someone else's child.
        using var other = await SetupAsync(first: "Bilal");
        Assert.Equal(404, (await other.School.Admin.GetAsync("/v1/t/{tenantId}/pickup-requests/{requestId}", other.School.P($"/pickup-requests/{id}"))).Status);
        Assert.Equal(404, (await other.Guardian.GetAsync("/v1/me/pickup-requests/{requestId}", $"/v1/me/pickup-requests/{id}")).Status);
        var foreign = await other.Guardian.PostAsync("/v1/me/pickup-requests", new { tenantId = other.School.TenantId, studentIds = new[] { s.StudentId } }, headers: PlatformTestData.Idem());
        Assert.Equal("GUARDIAN_NOT_LINKED", foreign.Code);
    }

    [Fact]
    public async Task Location_rule_rejects_requests_away_from_school()
    {
        using var s = await SetupAsync(settings: x => x["locationRule"] = new JsonObject
        {
            ["enabled"] = true,
            ["center"] = new JsonObject { ["lat"] = 24.7136, ["lng"] = 46.6753 },
            ["radiusMeters"] = 300,
            ["maxAccuracyMeters"] = 100,
        });
        var none = await RequestAsync(s);
        Assert.Equal("LOCATION_REQUIRED", none.Code);
        var far = await s.Guardian.PostAsync("/v1/me/pickup-requests", new
        {
            tenantId = s.School.TenantId,
            studentIds = new[] { s.StudentId },
            location = new { lat = 24.75, lng = 46.70, accuracyMeters = 20, capturedAt = DateTimeOffset.UtcNow },
        }, headers: PlatformTestData.Idem());
        Assert.Equal("OUTSIDE_PICKUP_ZONE", far.Code);
        var near = await s.Guardian.PostAsync("/v1/me/pickup-requests", new
        {
            tenantId = s.School.TenantId,
            studentIds = new[] { s.StudentId },
            location = new { lat = 24.7137, lng = 46.6754, accuracyMeters = 20, capturedAt = DateTimeOffset.UtcNow },
        }, headers: PlatformTestData.Idem());
        Assert.Equal(201, near.Status);
    }

    [Fact]
    public async Task Timeout_sweep_reminds_then_raises_an_exception_that_staff_resolve()
    {
        using var s = await SetupAsync();
        var id = (await RequestAsync(s))["created"][0].GetProperty("id").GetGuid();
        await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, s.School.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem());
        try
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(6));
            Assert.True(await SweepAsync() >= 1);
            var reminded = await s.School.Admin.GetAsync("/v1/t/{tenantId}/pickup-requests/{requestId}", s.School.P($"/pickup-requests/{id}"));
            Assert.Equal("sent_out", reminded["state"].GetString());
            Assert.NotEqual(JsonValueKind.Null, reminded["reminderSentAt"].ValueKind);

            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            await SweepAsync();
            var ex = await s.School.Admin.GetAsync("/v1/t/{tenantId}/pickup-requests/{requestId}", s.School.P($"/pickup-requests/{id}"));
            Assert.Equal("exception", ex["state"].GetString());
            Assert.Equal("system", ex["history"].EnumerateArray().Last().GetProperty("actorType").GetString());
        }
        finally
        {
            factory.Clock.Reset();
        }

        var resolved = await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/resolve",
            new { resolution = "staff_confirmed_handoff", note = "Handed over at the gate" }, s.School.P($"/pickup-requests/{id}/resolve"));
        Assert.Equal(200, resolved.Status);
        Assert.Equal("resolved", resolved["state"].GetString());
        Assert.Equal("staff_confirmed_handoff", resolved["resolution"].GetString());
    }

    [Fact]
    public async Task Display_pairs_once_shows_the_privacy_reduced_board_and_can_be_revoked()
    {
        using var s = await SetupAsync();
        using var tv = factory.Api();
        var session = await tv.PostAsync("/v1/display/pairing-sessions", new { appVersion = "1.0.0" });
        Assert.Equal(201, session.Status);
        var sessionId = session["pairingSessionId"].GetGuid();
        var secret = new Dictionary<string, string> { ["X-Pairing-Secret"] = session["pollSecret"].GetString()! };
        var poll = await tv.SendAsync(HttpMethod.Get, "/v1/display/pairing-sessions/{pairingSessionId}", $"/v1/display/pairing-sessions/{sessionId}", null, secret);
        Assert.Equal("pending", poll["status"].GetString());

        Assert.Equal("PAIRING_CODE_INVALID", (await s.School.Admin.PostAsync("/v1/t/{tenantId}/displays/pair", new { pairingCode = "ZZZZZZZZ", name = "Gate" }, s.School.P("/displays/pair"))).Code);
        var paired = await s.School.Admin.PostAsync("/v1/t/{tenantId}/displays/pair", new { pairingCode = session["pairingCode"].GetString(), name = "Front gate" }, s.School.P("/displays/pair"));
        Assert.Equal(201, paired.Status);
        var displayId = paired["id"].GetGuid();

        poll = await tv.SendAsync(HttpMethod.Get, "/v1/display/pairing-sessions/{pairingSessionId}", $"/v1/display/pairing-sessions/{sessionId}", null, secret);
        var token = poll["displayToken"].GetString();
        Assert.False(string.IsNullOrEmpty(token));
        var second = await tv.SendAsync(HttpMethod.Get, "/v1/display/pairing-sessions/{pairingSessionId}", $"/v1/display/pairing-sessions/{sessionId}", null, secret);
        Assert.Equal(JsonValueKind.Null, second["displayToken"].ValueKind); // handed over once

        tv.BearerToken = token;
        var empty = await tv.GetAsync("/v1/display/feed");
        Assert.Equal(200, empty.Status);
        Assert.Empty(empty["items"].EnumerateArray());
        Assert.Contains("Grade 1", empty["classLabels"].EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("en", empty["settings"].GetProperty("language").GetString()); // the board's labels follow the school's default

        await RequestAsync(s);
        var feed = await tv.GetAsync("/v1/display/feed");
        var board = Assert.Single(feed["items"].EnumerateArray());
        Assert.Equal("Amira T.", board.GetProperty("displayName").GetString());
        Assert.False(feed.Raw.Contains("Parent of", StringComparison.Ordinal)); // no guardian names on the board
        var events = await tv.GetAsync("/v1/display/feed/events", "/v1/display/feed/events?afterSeq=0");
        Assert.Equal("display.item.upserted", Assert.Single(events["events"].EnumerateArray()).GetProperty("type").GetString());
        Assert.Equal(200, (await tv.PostAsync("/v1/display/heartbeat", new { appVersion = "1.0.1" })).Status);

        var list = await s.School.Admin.GetAsync("/v1/t/{tenantId}/displays", s.School.P("/displays"));
        Assert.True(Assert.Single(list["items"].EnumerateArray()).GetProperty("online").GetBoolean());

        var revoked = await s.School.Admin.PostAsync("/v1/t/{tenantId}/displays/{displayId}/revoke", null, s.School.P($"/displays/{displayId}/revoke"));
        Assert.Equal("revoked", revoked["state"].GetString());
        Assert.Equal("DISPLAY_REVOKED", (await tv.GetAsync("/v1/display/feed")).Code);
    }

    [Fact]
    public async Task Queue_hub_delivers_events_to_staff_who_joined()
    {
        using var s = await SetupAsync();
        var ticket = await s.School.Admin.PostAsync("/v1/auth/realtime-tickets", new { hub = "queue" });
        Assert.Equal(200, ticket.Status);
        var server = factory.Server;
        await using var hub = new HubConnectionBuilder()
            .WithUrl($"{server.BaseAddress}hubs/queue?access_token={Uri.EscapeDataString(ticket["ticket"].GetString()!)}", o =>
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await server.CreateWebSocketClient().ConnectAsync(ctx.Uri, ct);
            })
            .Build();
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("event", e => received.TrySetResult(e));
        await hub.StartAsync();
        var join = await hub.InvokeAsync<JsonElement>("JoinTenantQueue", new { tenantId = s.School.TenantId, lastSeq = (long?)null });
        Assert.Equal("snapshot", join.GetProperty("catchUp").GetString());

        await RequestAsync(s);
        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("queue.request.created", e.GetProperty("type").GetString());
        Assert.Equal(1, e.GetProperty("seq").GetInt64());
        Assert.Equal("Amira", e.GetProperty("data").GetProperty("item").GetProperty("student").GetProperty("firstName").GetString());

        // Tickets are single-use.
        await using var replay = new HubConnectionBuilder()
            .WithUrl($"{server.BaseAddress}hubs/queue?access_token={Uri.EscapeDataString(ticket["ticket"].GetString()!)}", o =>
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await server.CreateWebSocketClient().ConnectAsync(ctx.Uri, ct);
            })
            .Build();
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await replay.StartAsync();
            await replay.InvokeAsync<JsonElement>("JoinTenantQueue", new { tenantId = s.School.TenantId });
        });
    }

    [Fact]
    public async Task Reports_pickups_unresolved_guardian_activity_usage_and_csv()
    {
        using var s = await SetupAsync(first: "Reem");
        var id = (await RequestAsync(s))["created"][0].GetProperty("id").GetGuid();
        await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, s.School.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem());
        try
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(3));
            Assert.Equal(200, (await s.Guardian.PostAsync("/v1/me/pickup-requests/{requestId}/acknowledge", null, $"/v1/me/pickup-requests/{id}/acknowledge", PlatformTestData.Idem())).Status);
        }
        finally
        {
            factory.Clock.Reset();
        }

        var pickups = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/pickups", s.School.P("/reports/pickups"));
        Assert.Equal(200, pickups.Status);
        var row = Assert.Single(pickups["items"].EnumerateArray());
        Assert.Equal(id, row.GetProperty("requestId").GetGuid());
        Assert.StartsWith("Reem ", row.GetProperty("studentName").GetString());
        Assert.True(row.GetProperty("minutesToAcknowledge").GetDouble() >= 3);
        Assert.Equal(1, pickups["totals"].GetProperty("requests").GetInt32());
        Assert.Equal(1, pickups["totals"].GetProperty("acknowledged").GetInt32());

        var filtered = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/pickups", s.School.P("/reports/pickups?state=cancelled"));
        Assert.Empty(filtered["items"].EnumerateArray());

        var unresolved = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/unresolved", s.School.P("/reports/unresolved"));
        Assert.Empty(unresolved["items"].EnumerateArray());

        var activity = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/guardian-activity", s.School.P("/reports/guardian-activity"));
        var top = activity["items"][0];
        Assert.Equal(1, top.GetProperty("requests").GetInt32());
        Assert.Equal(1, top.GetProperty("acknowledged").GetInt32());

        var usage = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/usage", s.School.P("/reports/usage"));
        Assert.Equal(200, usage.Status);
        var day = usage["days"].EnumerateArray().Last();
        Assert.Equal(1, day.GetProperty("requests").GetInt32());
        Assert.Equal(1, day.GetProperty("activeGuardians").GetInt32());

        // Platform usage counts the same pickup.
        var (platform, _) = await PlatformTestData.SuperAdminAsync(factory);
        using (platform)
        {
            var pu = (await platform.GetAsync("/v1/platform/tenants/{tenantId}/usage", $"/v1/platform/tenants/{s.School.TenantId}/usage"))["pickups"];
            Assert.Equal(1, pu.GetProperty("today").GetInt32());
            Assert.Equal(1, pu.GetProperty("last7Days").GetInt32());
            Assert.Equal(1, pu.GetProperty("last30Days").GetInt32());
            Assert.Equal(0, pu.GetProperty("unresolvedLast30Days").GetInt32());
        }

        var badRange = await s.School.Admin.GetAsync("/v1/t/{tenantId}/reports/pickups", s.School.P("/reports/pickups?from=2026-02-01&to=2026-01-01"));
        Assert.Equal("VALIDATION_FAILED", badRange.Code);

        // CSV export (Standard plan includes reports.export; school admins hold the export permission).
        using var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", s.School.Admin.BearerToken);
        using var csv = await http.GetAsync(s.School.P("/reports/pickups?format=csv"));
        Assert.Equal(200, (int)csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Contains("pickups.csv", csv.Content.Headers.ContentDisposition?.ToString() ?? string.Join(';', csv.Headers.GetValues("Content-Disposition")));
        var lines = (await csv.Content.ReadAsStringAsync()).Split([(char)13, (char)10], StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("queueDate,studentName,", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains(",acknowledged,", lines[1]);

        // Another school's admin cannot read this school's reports.
        using var other = await SetupAsync(first: "Other");
        var foreign = await other.School.Admin.GetAsync("/v1/t/{tenantId}/reports/pickups", $"/v1/t/{s.School.TenantId}/reports/pickups");
        Assert.Equal(404, foreign.Status);
    }

    private HubConnection Hub(string path, string accessToken)
    {
        var server = factory.Server;
        return new HubConnectionBuilder()
            .WithUrl($"{server.BaseAddress}{path}?access_token={Uri.EscapeDataString(accessToken)}", o =>
            {
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (ctx, ct) => await server.CreateWebSocketClient().ConnectAsync(ctx.Uri, ct);
            })
            .Build();
    }

    [Fact]
    public async Task Guardian_and_display_hubs_deliver_events()
    {
        using var s = await SetupAsync(first: "Huda");

        // TV: pair, connect with the display token, say hello.
        using var tv = factory.Api();
        var session = await tv.PostAsync("/v1/display/pairing-sessions", new { appVersion = "1.0.0" });
        var secret = new Dictionary<string, string> { ["X-Pairing-Secret"] = session["pollSecret"].GetString()! };
        Assert.Equal(201, (await s.School.Admin.PostAsync("/v1/t/{tenantId}/displays/pair", new { pairingCode = session["pairingCode"].GetString(), name = "Gate" }, s.School.P("/displays/pair"))).Status);
        var poll = await tv.SendAsync(HttpMethod.Get, "/v1/display/pairing-sessions/{pairingSessionId}", $"/v1/display/pairing-sessions/{session["pairingSessionId"].GetGuid()}", null, secret);
        var displayToken = poll["displayToken"].GetString()!;

        await using var display = Hub("hubs/display", displayToken);
        var boardEvent = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        display.On<JsonElement>("event", e => boardEvent.TrySetResult(e));
        await display.StartAsync();
        var hello = await display.InvokeAsync<JsonElement>("Hello", new { lastSeq = (long?)null, appVersion = "1.0.0" });
        Assert.Equal("snapshot", hello.GetProperty("catchUp").GetString());

        // Guardian: connect with the guardian access token (device bound through the token's claim).
        await using var guardian = Hub("hubs/guardian", s.Guardian.BearerToken!);
        var guardianEvents = new List<JsonElement>();
        var sentOut = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        guardian.On<JsonElement>("event", e =>
        {
            lock (guardianEvents)
            {
                guardianEvents.Add(e);
            }

            if (e.GetProperty("type").GetString() == "guardian.request.status_changed"
                && e.GetProperty("data").GetProperty("request").GetProperty("state").GetString() == "sent_out")
            {
                sentOut.TrySetResult(e);
            }
        });
        await guardian.StartAsync();

        var id = (await RequestAsync(s))["created"][0].GetProperty("id").GetGuid();
        var board = await boardEvent.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("display.item.upserted", board.GetProperty("type").GetString());
        Assert.DoesNotContain("Parent of", board.GetRawText(), StringComparison.Ordinal);

        await s.School.Admin.PostAsync("/v1/t/{tenantId}/pickup-requests/{requestId}/sent-out", null, s.School.P($"/pickup-requests/{id}/sent-out"), PlatformTestData.Idem());
        var changed = await sentOut.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(id, changed.GetProperty("data").GetProperty("request").GetProperty("id").GetGuid());

        // A display token is not a guardian token, and a revoked display cannot reconnect.
        await using var wrong = Hub("hubs/guardian", displayToken);
        await Assert.ThrowsAnyAsync<Exception>(() => wrong.StartAsync());
        await s.School.Admin.PostAsync("/v1/t/{tenantId}/displays/{displayId}/revoke", null,
            s.School.P($"/displays/{(await s.School.Admin.GetAsync("/v1/t/{tenantId}/displays", s.School.P("/displays")))["items"][0].GetProperty("id").GetGuid()}/revoke"));
        await using var again = Hub("hubs/display", displayToken);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await again.StartAsync();
            await again.InvokeAsync<JsonElement>("Hello", new { lastSeq = (long?)null, appVersion = "1.0.0" });
        });
    }
}
