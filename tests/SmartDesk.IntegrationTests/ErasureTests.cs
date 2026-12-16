using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using SmartDesk.Infrastructure.Identity;
using SmartDesk.Infrastructure.Persistence.Seed;

namespace SmartDesk.IntegrationTests;

// Erasing a former employee's personal data over HTTP, on PostgreSQL (ADR-0074): the bookings,
// the history's own saves and its jsonb changes, as the real pipeline writes them.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ErasureTests(PostgresApiFixture fixture)
{
    private const string Temporary = "Temp-Pass-2026";
    private const string OwnPassword = "Leylas-Own-Pass-1";

    [Fact]
    public async Task An_erased_former_employee_is_a_former_user_everywhere_and_nothing_says_who_they_were()
    {
        var admin = Client((await LoginAsync("admin@smartdesk.local", IdentityDataSeeder.DemoPassword)).AccessToken);
        var email = $"leaver-{Guid.NewGuid():N}@integration.example";
        var created = await admin.PostAsJsonAsync("/api/users", new
        {
            firstName = "Leyla",
            lastName = "Leaver",
            email,
            role = "Employee",
            password = Temporary,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<Account>())!.Id;
        var temporary = Client((await LoginAsync(email, Temporary)).AccessToken);
        var changed = await temporary.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = Temporary, newPassword = OwnPassword });
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        var leyla = Client((await changed.Content.ReadFromJsonAsync<LoginBody>())!.AccessToken);

        var room = await AddRoomAsync(admin);
        var booked = await leyla.PostAsJsonAsync("/api/reservations", new
        {
            resourceId = room,
            startDateTime = Start(10),
            endDateTime = Start(11),
            note = "Dentist after",
        });
        booked.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = (await booked.Content.ReadFromJsonAsync<Booking>())!.Id;
        var invited = await admin.PostAsJsonAsync("/api/reservations", new
        {
            resourceId = room,
            startDateTime = Start(13),
            endDateTime = Start(14),
            attendeeIds = new[] { id },
        });
        invited.StatusCode.Should().Be(HttpStatusCode.Created);
        var meeting = (await invited.Content.ReadFromJsonAsync<Booking>())!.Id;

        // Someone who may still sign in isn't a former employee.
        (await admin.PostAsync($"/api/users/{id}/erase", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsync($"/api/users/{id}/disable", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var erased = await admin.PostAsync($"/api/users/{id}/erase", null);

        erased.StatusCode.Should().Be(HttpStatusCode.OK);
        var account = (await erased.Content.ReadFromJsonAsync<Account>())!;
        account.DisplayName.Should().Be("Former user");
        account.Email.Should().BeEmpty();
        account.ErasedAt.Should().NotBeNull();
        (await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = OwnPassword }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await admin.PostAsync($"/api/users/{id}/enable", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.GetFromJsonAsync<List<Account>>($"/api/users?search={email}"))!.Should().BeEmpty();

        // Their booking is called off without its note; they're off the meeting still to come.
        var theirs = (await admin.GetFromJsonAsync<Booking>($"/api/reservations/{booking}"))!;
        theirs.Status.Should().Be("Cancelled");
        theirs.Note.Should().BeNull();
        theirs.UserDisplayName.Should().Be("Former user");
        (await admin.GetFromJsonAsync<Booking>($"/api/reservations/{meeting}"))!.Attendees.Should().BeEmpty();

        // The history still says what happened, and who did it, but not who they were.
        var accountHistory = (await admin.GetFromJsonAsync<Page>($"/api/audit?entityType=User&entityId={id}"))!;
        accountHistory.Items.Should().HaveCountGreaterThanOrEqualTo(3).And.OnlyContain(e => e.Label == null);
        accountHistory.Items.SelectMany(e => e.Changes).Should().Contain(c => c.Property == "ErasedAt" && c.New != null);
        accountHistory.Items.SelectMany(e => e.Changes).Where(c => c.Property is "FirstName" or "LastName" or "Email")
            .Should().OnlyContain(c => (c.Old == null || c.Old == "***") && (c.New == null || c.New == "***"));
        accountHistory.People[id].Should().Be("Former user");
        var roomHistory = await admin.GetStringAsync($"/api/audit?resourceId={room}");
        roomHistory.Should().Contain("Cancelled").And.NotContain("Dentist after");
        var everything = await admin.GetStringAsync("/api/audit?area=accounts&take=200");
        everything.Should().NotContain("Leyla").And.NotContain(email);
    }

    private async Task<LoginBody> LoginAsync(string email, string password)
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginBody>())!;
    }

    private HttpClient Client(string accessToken)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static DateTime Start(int hour) => DateTime.UtcNow.Date.AddDays(131).AddHours(hour);

    private static async Task<Guid> AddRoomAsync(HttpClient admin)
    {
        var response = await admin.PostAsJsonAsync("/api/resources", new
        {
            name = $"Erasure room {Guid.NewGuid():N}"[..21],
            resourceTypeId = ResourceTypeSeedData.MeetingRoomId,
            capacity = 6,
            location = "3rd Floor",
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Room>())!.Id;
    }

    private sealed record LoginBody(string AccessToken);

    private sealed record Account(Guid Id, string DisplayName, string Email, DateTime? ErasedAt);

    private sealed record Room(Guid Id);

    private sealed record Booking(Guid Id, string Status, string? Note, string? UserDisplayName, List<Attendee> Attendees);

    private sealed record Attendee(Guid UserId);

    private sealed record Change(string Property, string? Old, string? New);

    private sealed record Entry(string EntityType, string? Label, List<Change> Changes);

    private sealed record Page(List<Entry> Items, Dictionary<Guid, string> People);
}
