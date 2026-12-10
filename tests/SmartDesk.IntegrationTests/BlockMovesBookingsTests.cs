using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using SmartDesk.Infrastructure.Identity;

namespace SmartDesk.IntegrationTests;

// Closing a resource moves its bookings to one like it instead of cancelling them, through the
// real pipeline on PostgreSQL (ADR-0070): the plan says where each would go, the block moves
// them there, and their people hear where and why. Two closures moving bookings into each
// other's resources at once take their locks in one order, so neither waits forever.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BlockMovesBookingsTests(PostgresApiFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task The_plan_says_where_a_booking_would_go_and_the_block_moves_it_there()
    {
        var admin = await ClientAsync("admin@smartdesk.local");
        var owner = await ClientAsync("employee1@smartdesk.local");
        // A feature only these two have puts the other one first among the free desks.
        var feature = $"Dock {Guid.NewGuid():N}";
        var closed = await AddDeskAsync(admin, feature);
        var other = await AddDeskAsync(admin, feature);
        var start = DateTime.UtcNow.Date.AddDays(150).AddHours(9);
        var booking = await BookAsync(owner, closed, start.AddHours(1));

        var plan = (await admin.GetFromJsonAsync<Plan>(
            $"/api/resource-blocks/plan?resourceId={closed}&startDateTime={Iso(start)}&endDateTime={Iso(start.AddHours(8))}", Json))!;

        var planned = plan.Bookings.Should().ContainSingle().Subject;
        planned.ReservationId.Should().Be(booking);
        planned.UserDisplayName.Should().NotBeNullOrEmpty();
        planned.UnderWay.Should().BeFalse();
        planned.MoveTo.Should().Be(other);
        planned.Options[0].Id.Should().Be(other);

        var created = await admin.PostAsJsonAsync("/api/resource-blocks", new
        {
            resourceId = closed,
            startDateTime = start,
            endDateTime = start.AddHours(8),
            reason = "Air conditioning broken",
            moves = new[] { new { reservationId = booking, resourceId = other } },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var moved = (await owner.GetFromJsonAsync<Row>($"/api/reservations/{booking}", Json))!;
        moved.Should().Be(new Row(booking, other, "Confirmed"));
        var inbox = (await owner.GetFromJsonAsync<List<InboxRow>>("/api/inbox", Json))!;
        inbox.Should().ContainSingle(m => m.Kind == "MovedByBlock" && m.ReservationId == booking
            && m.FormerResourceName != null && m.FormerResourceName.StartsWith("Move desk")
            && m.Reason == "Air conditioning broken" && m.SenderName != null);
    }

    [Fact]
    public async Task Two_closures_moving_bookings_into_each_others_resource_at_once_never_deadlock()
    {
        var admin = await ClientAsync("admin@smartdesk.local");
        var otherAdmin = await ClientAsync("admin@smartdesk.local");
        var owner = await ClientAsync("employee1@smartdesk.local");
        var start = DateTime.UtcNow.Date.AddDays(151).AddHours(9);

        for (var round = 0; round < 8; round++)
        {
            var first = await AddDeskAsync(admin);
            var second = await AddDeskAsync(admin);
            var onFirst = await BookAsync(owner, first, start.AddHours(1));
            var onSecond = await BookAsync(owner, second, start.AddHours(3));

            var responses = await Task.WhenAll(
                admin.PostAsJsonAsync("/api/resource-blocks", Closing(first, start, onFirst, second)),
                otherAdmin.PostAsJsonAsync("/api/resource-blocks", Closing(second, start, onSecond, first)));

            // One of them, or both one after the other; never a server error.
            responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Created || s == HttpStatusCode.Conflict);
            responses.Should().Contain(r => r.StatusCode == HttpStatusCode.Created);
        }
    }

    private static object Closing(Guid resource, DateTime start, Guid booking, Guid to) => new
    {
        resourceId = resource,
        startDateTime = start,
        endDateTime = start.AddHours(8),
        reason = "Repairs",
        moves = new[] { new { reservationId = booking, resourceId = to } },
    };

    private static string Iso(DateTime utc) =>
        Uri.EscapeDataString(utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

    private static async Task<Guid> BookAsync(HttpClient owner, Guid resource, DateTime start)
    {
        var booked = await owner.PostAsJsonAsync(
            "/api/reservations", new { resourceId = resource, startDateTime = start, endDateTime = start.AddHours(1) });
        booked.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await booked.Content.ReadFromJsonAsync<Row>(Json))!.Id;
    }

    // A shared desk of its own, so no other booking is in the way.
    private static async Task<Guid> AddDeskAsync(HttpClient admin, params string[] features)
    {
        var types = (await admin.GetFromJsonAsync<List<NamedRow>>("/api/resource-types"))!;
        var created = await admin.PostAsJsonAsync("/api/resources", new
        {
            name = $"Move desk {Guid.NewGuid():N}",
            resourceTypeId = types.Single(t => t.Name == "Desk").Id,
            capacity = 1,
            location = "Integration floor",
            features,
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

    private sealed record Row(Guid Id, Guid ResourceId, string Status);

    private sealed record Plan(List<PlannedRow> Bookings);

    private sealed record PlannedRow(
        Guid ReservationId, string? UserDisplayName, bool UnderWay, Guid? MoveTo, List<NamedRow> Options);

    private sealed record InboxRow(string Kind, Guid? ReservationId, string? Reason, string? SenderName, string? FormerResourceName);
}
