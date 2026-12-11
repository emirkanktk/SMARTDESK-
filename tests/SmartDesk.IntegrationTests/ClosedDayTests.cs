using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using SmartDesk.Infrastructure.Identity;

namespace SmartDesk.IntegrationTests;

// Closing the office for a day, through the real pipeline on PostgreSQL (ADR-0071): its bookings
// go only when the Admin says so, their people hear why, and nothing is booked for it until it's
// open again. Its day is one no other test books, and it's opened again at the end: the database
// is shared.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ClosedDayTests(PostgresApiFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    [Fact]
    public async Task A_closed_day_takes_its_bookings_only_when_asked_and_nothing_is_booked_for_it_until_it_opens()
    {
        var admin = await ClientAsync("admin@smartdesk.local");
        var employee = await ClientAsync("employee1@smartdesk.local");
        var desk = await AddDeskAsync(admin);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(165);
        var date = day.ToString("yyyy-MM-dd");
        var start = Local(day, 10);
        var booking = new { resourceId = desk, startDateTime = start, endDateTime = start.AddHours(1) };

        var booked = await employee.PostAsJsonAsync("/api/reservations", booking);
        booked.StatusCode.Should().Be(HttpStatusCode.Created);
        var reservation = (await booked.Content.ReadFromJsonAsync<Row>(Json))!;

        var close = new { date, name = "Company Day" };
        (await employee.PostAsJsonAsync("/api/closed-days", close)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var plan = (await admin.GetFromJsonAsync<Plan>($"/api/closed-days/plan?date={date}", Json))!;
        plan.Bookings.Should().ContainSingle(b => b.ReservationId == reservation.Id && b.EndsAt == null);

        var refused = await admin.PostAsJsonAsync("/api/closed-days", close);
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadFromJsonAsync<Problem>(Json))!.Code.Should().Be("closed-day-has-bookings");

        var created = await admin.PostAsJsonAsync("/api/closed-days", new { close.date, close.name, cancelReservations = true });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var closed = (await created.Content.ReadFromJsonAsync<ClosedDay>(Json))!;

        (await employee.GetFromJsonAsync<Row>($"/api/reservations/{reservation.Id}", Json))!.Status.Should().Be("Cancelled");
        (await employee.GetFromJsonAsync<List<InboxRow>>("/api/inbox", Json))!.Should().ContainSingle(m =>
            m.Kind == "CancelledByClosedDay" && m.ReservationId == reservation.Id && m.Reason == "Company Day" && m.SenderName != null);
        (await employee.GetFromJsonAsync<List<ClosedDay>>($"/api/closed-days?from={date}&to={date}", Json))!
            .Should().ContainSingle().Which.Name.Should().Be("Company Day");

        var shut = await employee.PostAsJsonAsync("/api/reservations", booking);
        shut.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await shut.Content.ReadAsStringAsync()).Should().Contain("Company Day");
        var twice = await admin.PostAsJsonAsync("/api/closed-days", close);
        twice.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await twice.Content.ReadFromJsonAsync<Problem>(Json))!.Code.Should().Be("closed-day-exists");

        (await admin.DeleteAsync($"/api/closed-days/{closed.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await employee.PostAsJsonAsync("/api/reservations", booking)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Admins_see_a_years_public_holidays_when_theyre_known()
    {
        var admin = await ClientAsync("admin@smartdesk.local");
        var employee = await ClientAsync("employee1@smartdesk.local");

        var holidays = (await admin.GetFromJsonAsync<List<Holiday>>("/api/closed-days/holidays/2027", Json))!;
        holidays.Should().HaveCount(16);
        holidays.Should().ContainSingle(h => h.Date == "2027-10-28").Which.ClosesAt.Should().StartWith("13:00");

        (await admin.GetAsync("/api/closed-days/holidays/2031")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await employee.GetAsync("/api/closed-days/holidays/2027")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // A local time on the office's clock, in UTC.
    private static DateTime Local(DateOnly day, int hour) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, 0)), Istanbul);

    // A shared desk of its own, so no other booking is in the way.
    private static async Task<Guid> AddDeskAsync(HttpClient admin)
    {
        var types = (await admin.GetFromJsonAsync<List<NamedRow>>("/api/resource-types"))!;
        var created = await admin.PostAsJsonAsync("/api/resources", new
        {
            name = $"Closed day desk {Guid.NewGuid():N}",
            resourceTypeId = types.Single(t => t.Name == "Desk").Id,
            capacity = 1,
            location = "Integration floor",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await created.Content.ReadFromJsonAsync<NamedRow>())!.Id;
    }

    private async Task<HttpClient> ClientAsync(string email)
    {
        var response = await fixture.CreateClient().PostAsJsonAsync(
            "/api/auth/login", new { email, password = IdentityDataSeeder.DemoPassword });
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginBody>())!;
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    private sealed record LoginBody(string AccessToken);

    private sealed record NamedRow(Guid Id, string Name);

    private sealed record Row(Guid Id, string Status);

    private sealed record ClosedDay(Guid Id, string Date, string Name, string? ClosesAt);

    private sealed record Plan(List<PlannedRow> Bookings);

    private sealed record PlannedRow(Guid ReservationId, DateTime? EndsAt);

    private sealed record Holiday(string Date, string Name, string? ClosesAt, bool Added, bool Past, int Bookings);

    private sealed record InboxRow(string Kind, Guid? ReservationId, string? Reason, string? SenderName);

    private sealed record Problem(string? Code);
}
