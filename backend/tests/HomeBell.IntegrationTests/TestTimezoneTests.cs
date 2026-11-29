using HomeBell.IntegrationTests.Infrastructure;

namespace HomeBell.IntegrationTests;

/// <summary>Guards the test-school timezone choice that keeps time-sensitive tests away from local midnight.</summary>
public sealed class TestTimezoneTests
{
    [Fact]
    public void Chosen_timezone_is_far_from_local_midnight_at_any_time_of_day()
    {
        var start = new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);
        for (var t = start; t < start.AddDays(1); t = t.AddMinutes(15))
        {
            var zone = PlatformTestData.MiddayTimezone(t);
            var local = PlatformTestData.LocalTime(t, zone);
            Assert.InRange(local, TimeSpan.FromHours(9), TimeSpan.FromHours(15));
        }
    }
}
