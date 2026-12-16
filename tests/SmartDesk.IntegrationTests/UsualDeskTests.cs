using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Identity;
using SmartDesk.Infrastructure.Persistence;
using SmartDesk.Infrastructure.Persistence.Seed;

namespace SmartDesk.IntegrationTests;

// The usual desk on the dashboard over HTTP, on PostgreSQL (ADR-0075): worked out from the
// bookings someone has made, and booked in one tap with the times it offers.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UsualDeskTests(PostgresApiFixture fixture)
{
    private const string Temporary = "Temp-Pass-2026";
    private const string OwnPassword = "Desk-Habit-Pass-1";
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    [Fact]
    public async Task The_desk_booked_twice_is_offered_on_the_next_days_and_one_tap_books_it()
    {
        var admin = Client((await LoginAsync("admin@smartdesk.local", IdentityDataSeeder.DemoPassword)).AccessToken);
        var (id, employee) = await NewEmployeeAsync(admin);
        var floor = $"Floor {Guid.NewGuid():N}"[..14];
        var usual = await AddDeskAsync(admin, floor);
        var nearby = await AddDeskAsync(admin, floor);

        // No habit yet: nothing to offer.
        (await employee.GetAsync("/api/dashboard/usual-desk")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Booked twice before, 09:00-18:00 on the office's clock.
        using (var scope = fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SmartDeskDbContext>();
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Istanbul));
            foreach (var daysBefore in new[] { 7, 14 })
            {
                var date = today.AddDays(-daysBefore);
                db.Reservations.Add(new Reservation
                {
                    ResourceId = usual,
                    UserId = id,
                    StartDateTime = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(9, 0)), Istanbul),
                    EndDateTime = TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(18, 0)), Istanbul),
                    Status = ReservationStatus.Confirmed,
                    ReminderMinutes = 15,
                });
            }

            await db.SaveChangesAsync();
        }

        var offered = (await employee.GetFromJsonAsync<UsualDesk>("/api/dashboard/usual-desk"))!;

        offered.ResourceId.Should().Be(usual);
        offered.Location.Should().Be(floor);
        offered.TimesBooked.Should().Be(2);
        offered.UsualStart.Should().Be("09:00:00");
        offered.UsualEnd.Should().Be("18:00:00");
        offered.ReminderMinutes.Should().Be(15);
        offered.NeedsApproval.Should().BeFalse();
        offered.Days.Should().NotBeEmpty().And.HaveCountLessThanOrEqualTo(5);
        offered.Days.Should().OnlyContain(d => d.State == "Free" && d.EndDateTime.TimeOfDay == new TimeSpan(15, 0, 0));
        offered.Days.Should().BeInAscendingOrder(d => d.Date);

        // One tap: the first day, as offered.
        var first = offered.Days[0];
        var booked = await employee.PostAsJsonAsync("/api/reservations", new
        {
            resourceId = usual,
            startDateTime = first.StartDateTime,
            endDateTime = first.EndDateTime,
            reminderMinutes = offered.ReminderMinutes,
        });
        booked.StatusCode.Should().Be(HttpStatusCode.Created);

        // Someone else has it on the next day: the desk on the same floor is offered instead.
        var second = offered.Days.Count > 1 ? offered.Days[1] : null;
        if (second is not null)
        {
            (await admin.PostAsJsonAsync("/api/reservations", new
            {
                resourceId = usual,
                startDateTime = second.StartDateTime.AddHours(2),
                endDateTime = second.StartDateTime.AddHours(3),
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var after = (await employee.GetFromJsonAsync<UsualDesk>("/api/dashboard/usual-desk"))!;

        after.TimesBooked.Should().Be(3, "the booking just made counts too");
        // Today goes once too little of it is left, and the clock may have moved on meanwhile.
        if (after.Days.SingleOrDefault(d => d.Date == first.Date) is { } day)
        {
            day.State.Should().Be("Booked");
            day.Booked!.ResourceId.Should().Be(usual);
        }
        if (second is not null)
        {
            var taken = after.Days.Single(d => d.Date == second.Date);
            taken.State.Should().Be("Taken");
            taken.Instead!.ResourceId.Should().Be(nearby);
            taken.Instead.Location.Should().Be(floor);
        }

        // Nobody else sees it as theirs.
        var others = await admin.GetAsync("/api/dashboard/usual-desk");
        if (others.StatusCode == HttpStatusCode.OK)
        {
            (await others.Content.ReadFromJsonAsync<UsualDesk>())!.ResourceId.Should().NotBe(usual);
        }
    }

    [Fact]
    public async Task Signed_out_it_isnt_there()
    {
        (await fixture.CreateClient().GetAsync("/api/dashboard/usual-desk")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<(Guid Id, HttpClient Client)> NewEmployeeAsync(HttpClient admin)
    {
        var email = $"habit-{Guid.NewGuid():N}@integration.example";
        var created = await admin.PostAsJsonAsync("/api/users", new
        {
            firstName = "Deniz",
            lastName = "Desk",
            email,
            role = "Employee",
            password = Temporary,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<Account>())!.Id;
        var temporary = Client((await LoginAsync(email, Temporary)).AccessToken);
        var changed = await temporary.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = Temporary, newPassword = OwnPassword });
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        return (id, Client((await changed.Content.ReadFromJsonAsync<LoginBody>())!.AccessToken));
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

    private static async Task<Guid> AddDeskAsync(HttpClient admin, string floor)
    {
        var response = await admin.PostAsJsonAsync("/api/resources", new
        {
            name = $"Desk {Guid.NewGuid():N}"[..13],
            resourceTypeId = ResourceTypeSeedData.DeskId,
            capacity = 1,
            location = floor,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    private sealed record LoginBody(string AccessToken);

    private sealed record Account(Guid Id);

    private sealed record Created(Guid Id);

    private sealed record DeskOption(Guid ResourceId, string ResourceName, string Location);

    private sealed record Day(DateOnly Date, DateTime StartDateTime, DateTime EndDateTime, string State, DeskOption? Booked, DeskOption? Instead);

    private sealed record UsualDesk(
        Guid ResourceId,
        string ResourceName,
        string Location,
        int TimesBooked,
        string UsualStart,
        string UsualEnd,
        int? ReminderMinutes,
        bool NeedsApproval,
        List<Day> Days);
}
