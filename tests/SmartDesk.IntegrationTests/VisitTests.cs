using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using SmartDesk.Infrastructure.Identity;

namespace SmartDesk.IntegrationTests;

// Visitors (ADR-0069) through the real pipeline on PostgreSQL: an employee registers one and gets
// their link once; the visitor, with nobody signed in, opens it and says they've arrived; their
// host is told, the lobby screens greet them, reception sees them; and nobody else can do any of it.
[Collection(PostgresApiCollection.Name)]
[Trait("Category", "Integration")]
public sealed class VisitTests(PostgresApiFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task A_visitor_arrives_with_their_link_their_host_is_told_and_the_lobby_greets_them()
    {
        var host = await ClientAsync("employee1@smartdesk.local");
        var admin = await ClientAsync("admin@smartdesk.local");
        var name = $"Deniz {Guid.NewGuid():N}"[..20];
        var expectedAt = DateTime.UtcNow.AddMinutes(30);

        var created = await host.PostAsJsonAsync("/api/visits", new
        {
            visitorName = name,
            visitorCompany = "Acme",
            expectedAt,
            note = "Gate B, then the third floor.",
            welcomeOnLobby = true,
        });

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        created.Headers.CacheControl!.NoStore.Should().BeTrue("the answer holds the visitor's token");
        var visit = (await created.Content.ReadFromJsonAsync<NewVisitBody>(Json))!;
        visit.Link.Should().MatchRegex($"^http://localhost:4200/visit/{visit.Visit.Id}#[0-9a-f]{{64}}$");
        var token = visit.Link[(visit.Link.IndexOf('#') + 1)..];

        // The visitor, signed in nowhere, opens it.
        var opened = await VisitorAsync(token).GetAsync($"/api/visits/{visit.Visit.Id}/invitation");
        opened.StatusCode.Should().Be(HttpStatusCode.OK);
        var invitation = (await opened.Content.ReadFromJsonAsync<InvitationBody>(Json))!;
        invitation.VisitorName.Should().Be(name);
        invitation.HostName.Should().NotBeNullOrEmpty();
        invitation.Note.Should().Be("Gate B, then the third floor.");
        invitation.ArrivedAt.Should().BeNull();

        var arrived = await VisitorAsync(token).PostAsync($"/api/visits/{visit.Visit.Id}/invitation/arrived", null);
        arrived.StatusCode.Should().Be(HttpStatusCode.OK);
        (await arrived.Content.ReadFromJsonAsync<InvitationBody>(Json))!.ArrivedAt.Should().NotBeNull();

        // Their host is told, the lobby screens greet them, and reception sees them in.
        (await host.GetFromJsonAsync<List<InboxRow>>("/api/inbox", Json))!
            .Should().ContainSingle(m => m.Kind == "VisitorArrived" && m.ResourceName == name && m.Note == "Acme" && m.SenderName == null);

        var screen = await admin.PostAsJsonAsync("/api/lobby-screens", new { name = $"Lobby {Guid.NewGuid():N}"[..20] });
        var screenLink = (await screen.Content.ReadFromJsonAsync<NewScreenBody>(Json))!.Link;
        var lobbyClient = fixture.CreateClient();
        lobbyClient.DefaultRequestHeaders.Add("X-Lobby-Token", screenLink[(screenLink.IndexOf('#') + 1)..]);
        var lobby = (await lobbyClient.GetFromJsonAsync<LobbyBody>("/api/lobby", Json))!;
        lobby.Welcomes.Should().Contain(w => w.Id == visit.Visit.Id && w.VisitorName == "Deniz" && w.HostName != null);

        (await host.GetFromJsonAsync<List<VisitBody>>("/api/visits/mine", Json))!
            .Should().Contain(v => v.Id == visit.Visit.Id && v.ArrivedAt != null);
        var day = expectedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        (await admin.GetFromJsonAsync<List<VisitBody>>($"/api/visits?date={day}", Json))!
            .Should().Contain(v => v.Id == visit.Visit.Id && v.HostName != null);

        // On the way out.
        var left = await VisitorAsync(token).PostAsync($"/api/visits/{visit.Visit.Id}/invitation/left", null);
        left.StatusCode.Should().Be(HttpStatusCode.OK);
        (await left.Content.ReadFromJsonAsync<InvitationBody>(Json))!.LeftAt.Should().NotBeNull();
        (await lobbyClient.GetFromJsonAsync<LobbyBody>("/api/lobby", Json))!
            .Welcomes.Should().NotContain(w => w.Id == visit.Visit.Id);
    }

    [Fact]
    public async Task Only_the_host_or_an_admin_manages_a_visit_and_nobody_without_its_link_sees_it()
    {
        var host = await ClientAsync("employee1@smartdesk.local");
        var colleague = await ClientAsync("employee2@smartdesk.local");
        var admin = await ClientAsync("admin@smartdesk.local");
        var visit = await RegisterAsync(host, DateTime.UtcNow.AddDays(1));
        var token = visit.Link[(visit.Link.IndexOf('#') + 1)..];

        (await colleague.PostAsync($"/api/visits/{visit.Visit.Id}/arrived", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await colleague.PostAsync($"/api/visits/{visit.Visit.Id}/link", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await colleague.DeleteAsync($"/api/visits/{visit.Visit.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await colleague.GetAsync("/api/visits")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await colleague.GetFromJsonAsync<List<VisitBody>>("/api/visits/mine", Json))!
            .Should().NotContain(v => v.Id == visit.Visit.Id);
        (await fixture.CreateClient().GetAsync("/api/visits/mine")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await fixture.CreateClient().GetAsync($"/api/visits/{visit.Visit.Id}/invitation")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await VisitorAsync(new string('a', 64)).GetAsync($"/api/visits/{visit.Visit.Id}/invitation"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A day early, the link only shows the visit.
        var early = await VisitorAsync(token).PostAsync($"/api/visits/{visit.Visit.Id}/invitation/arrived", null);
        early.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await early.Content.ReadFromJsonAsync<Problem>(Json))!.Code.Should().Be("visit-closed");

        // A new link stops the old one; reception lets them in; then it's no longer called off.
        var renewed = await host.PostAsync($"/api/visits/{visit.Visit.Id}/link", null);
        renewed.StatusCode.Should().Be(HttpStatusCode.OK);
        renewed.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await VisitorAsync(token).GetAsync($"/api/visits/{visit.Visit.Id}/invitation")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var atReception = await admin.PostAsync($"/api/visits/{visit.Visit.Id}/arrived", null);
        atReception.StatusCode.Should().Be(HttpStatusCode.OK);
        (await atReception.Content.ReadFromJsonAsync<VisitBody>(Json))!.ArrivedAt.Should().NotBeNull();
        var cancel = await host.DeleteAsync($"/api/visits/{visit.Visit.Id}");
        cancel.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await cancel.Content.ReadFromJsonAsync<Problem>(Json))!.Code.Should().Be("visit-arrived");

        // One still to come is called off, link and all.
        var other = await RegisterAsync(host, DateTime.UtcNow.AddDays(2));
        (await host.DeleteAsync($"/api/visits/{other.Visit.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await VisitorAsync(other.Link[(other.Link.IndexOf('#') + 1)..]).GetAsync($"/api/visits/{other.Visit.Id}/invitation"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_visitor_needs_a_name_and_a_time_that_can_still_come()
    {
        var host = await ClientAsync("employee1@smartdesk.local");

        var nameless = await host.PostAsJsonAsync("/api/visits", new { visitorName = " ", expectedAt = DateTime.UtcNow.AddHours(1) });
        var past = await host.PostAsJsonAsync("/api/visits", new { visitorName = "Deniz", expectedAt = DateTime.UtcNow.AddHours(-3) });
        var far = await host.PostAsJsonAsync("/api/visits", new { visitorName = "Deniz", expectedAt = DateTime.UtcNow.AddDays(100) });

        nameless.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        past.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        far.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await far.Content.ReadFromJsonAsync<ValidationProblem>(Json))!.Errors.Should().ContainKey("ExpectedAt");
    }

    private static async Task<NewVisitBody> RegisterAsync(HttpClient host, DateTime expectedAt)
    {
        var response = await host.PostAsJsonAsync("/api/visits", new { visitorName = "Mert Can", expectedAt });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NewVisitBody>(Json))!;
    }

    private HttpClient VisitorAsync(string token)
    {
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Add("X-Visit-Token", token);
        return client;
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

    private sealed record VisitBody(
        Guid Id, Guid HostId, string VisitorName, string? VisitorCompany, DateTime ExpectedAt, DateTime? ArrivedAt, DateTime? LeftAt, string? HostName);

    private sealed record NewVisitBody(VisitBody Visit, string Link);

    private sealed record InvitationBody(
        string VisitorName, string? HostName, DateTime ExpectedAt, string? Note, DateTime? ArrivedAt, DateTime? LeftAt);

    private sealed record InboxRow(string Kind, string ResourceName, string? Note, string? SenderName);

    private sealed record NewScreenBody(string Link);

    private sealed record WelcomeBody(Guid Id, string VisitorName, string? HostName);

    private sealed record LobbyBody(List<WelcomeBody> Welcomes);

    private sealed record Problem(string? Code);

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
