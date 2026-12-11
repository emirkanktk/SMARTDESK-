using System.Globalization;
using FluentAssertions;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Tests.Push;

// What a notification says (ADR-0056): in its reader's language, with the times in the office's
// zone, the way the inbox says it, and where tapping it goes.
public sealed class PushTextsTests
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(15);

    // 14:00-15:00 in Istanbul, on Wednesday 21 October 2026.
    private static readonly DateTime Start = new(2026, 10, 21, 11, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddHours(1);

    private static ReservationDto Booking(DateTime? start = null, DateTime? end = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), "Board Room", Guid.NewGuid(), "Meeting Room", "3rd Floor", Guid.NewGuid(),
        start ?? Start, end ?? End, ReservationStatus.Confirmed, null, 15, true, null, null);

    private static InboxMessageDto Message(InboxMessageKind kind, string? senderName = "Zeynep Kaya", string? reason = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), kind, Guid.NewGuid(), senderName is null ? null : Guid.NewGuid(),
        "Board Room", Start, End, null, reason, Start, null)
    {
        SenderName = senderName,
    };

    private static PushContent Compose(PushTopic topic, ReservationDto booking, CultureInfo culture) =>
        PushTexts.Compose(new PushNotice(topic, [booking.UserId]) { Reservation = booking }, culture, Istanbul, Grace);

    private static PushContent Compose(InboxMessageDto message, CultureInfo culture) =>
        PushTexts.Compose(new PushNotice(PushTopic.InboxMessage, [message.RecipientId]) { Message = message }, culture, Istanbul, Grace);

    [Fact]
    public void A_reminder_says_which_booking_in_the_readers_language_and_the_offices_time()
    {
        var booking = Booking();

        var turkish = Compose(PushTopic.StartingSoon, booking, Turkish);
        var english = Compose(PushTopic.StartingSoon, booking, English);

        turkish.Title.Should().Be("Rezervasyonunuz birazdan başlıyor");
        turkish.Body.Should().Be("Board Room, 21 Eki Çar 14:00–15:00");
        english.Title.Should().Be("Your booking starts soon");
        english.Body.Should().Be("Board Room, 21 Oct Wed 14:00–15:00");
        english.Url.Should().Be(PushTexts.BookingsUrl);
        english.Tag.Should().Be($"StartingSoon:{booking.Id}");
    }

    [Fact]
    public void A_warning_says_when_the_booking_is_released_and_has_a_tag_of_its_own()
    {
        var booking = Booking();

        var warning = Compose(PushTopic.ReleaseWarning, booking, English);

        warning.Body.Should().Be("Board Room, 21 Oct Wed 14:00–15:00. Unless someone checks in, it's released at 14:15.");
        warning.Tag.Should().NotBe(Compose(PushTopic.StartingSoon, booking, English).Tag);
        Compose(PushTopic.ReleaseWarning, booking, Turkish).Body
            .Should().Be("Board Room, 21 Eki Çar 14:00–15:00. Check-in yapılmazsa 14:15 itibarıyla boşaltılacak.");
    }

    [Fact]
    public void The_release_and_the_end_say_what_happens_now()
    {
        var booking = Booking();

        Compose(PushTopic.Released, booking, English).Body.Should().Be("Board Room, 21 Oct Wed 14:00–15:00: nobody checked in.");
        Compose(PushTopic.EndingSoon, booking, Turkish).Body.Should().Be("Board Room, bitiş 15:00. Uzatmak için dokunun.");
    }

    [Fact]
    public void A_booking_into_the_next_day_names_both_days()
    {
        var overnight = Booking(new DateTime(2026, 10, 21, 19, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 22, 6, 0, 0, DateTimeKind.Utc));

        Compose(PushTopic.StartingSoon, overnight, English).Body.Should().Be("Board Room, 21 Oct Wed 22:00 – 22 Oct Thu 09:00");
    }

    [Fact]
    public void An_inbox_message_reads_as_it_does_in_the_inbox_and_opens_it()
    {
        var invitation = Message(InboxMessageKind.MeetingInvitation);

        var english = Compose(invitation, English);
        var turkish = Compose(invitation, Turkish);

        english.Title.Should().Be("Zeynep Kaya invited you to a meeting");
        english.Body.Should().Be("Board Room, 21 Oct Wed 14:00–15:00");
        english.Url.Should().Be(PushTexts.InboxUrl);
        english.Tag.Should().Be($"inbox-{invitation.Id}");
        turkish.Title.Should().Be("Zeynep Kaya sizi bir toplantıya davet etti");
    }

    [Fact]
    public void A_meeting_released_has_nobody_behind_it()
    {
        Compose(Message(InboxMessageKind.MeetingCancelled, senderName: null), Turkish).Title
            .Should().Be("Davetli olduğunuz bir toplantı, kimse check-in yapmadığı için iptal edildi");
        Compose(Message(InboxMessageKind.MeetingCancelled), English).Title
            .Should().Be("Zeynep Kaya cancelled a meeting you were invited to");
    }

    [Fact]
    public void A_decline_gives_its_reason_cut_to_a_glance()
    {
        var reason = new string('x', 200);

        var declined = Compose(Message(InboxMessageKind.BookingDeclined, reason: reason), English);

        declined.Title.Should().Be("Zeynep Kaya declined your booking");
        declined.Body.Should().StartWith("Board Room, 21 Oct Wed 14:00–15:00. xxx").And.EndWith("…");
        declined.Body.Length.Should().Be("Board Room, 21 Oct Wed 14:00–15:00. ".Length + PushTexts.MaxDetailLength);
    }

    [Fact]
    public void A_request_for_approval_opens_the_approvals()
    {
        Compose(Message(InboxMessageKind.ApprovalRequested), English).Url.Should().Be(PushTexts.ApprovalsUrl);
    }

    [Fact]
    public void A_meeting_that_repeats_is_told_from_its_first_date()
    {
        var invitation = Message(InboxMessageKind.SeriesInvitation) with
        {
            Series = new ReservationSeriesDto(Guid.NewGuid(), RecurrenceFrequency.Weekly, 1, WeekDays.Wednesday, new DateOnly(2026, 12, 30), "Europe/Istanbul"),
        };

        Compose(invitation, English).Body.Should().Be("Board Room, from 21 Oct Wed 14:00–15:00");
        Compose(invitation, Turkish).Body.Should().Be("Board Room, 21 Eki Çar 14:00–15:00 itibarıyla");
    }

    [Fact]
    public void A_test_notification_opens_the_profile()
    {
        var test = PushTexts.Compose(new PushNotice(PushTopic.Test, [Guid.NewGuid()]), Turkish, Istanbul, Grace);

        test.Title.Should().Be("Bildirimler açık");
        test.Url.Should().Be(PushTexts.ProfileUrl);
    }

    // ADR-0062: the account signed in on a browser it hadn't been used on.
    [Fact]
    public void A_sign_in_on_a_new_device_says_which_when_and_how_and_opens_the_devices()
    {
        var session = Guid.NewGuid();
        var phone = new NewSignIn(
            session,
            "Mozilla/5.0 (iPhone; CPU iPhone OS 26_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.1 Mobile/15E148 Safari/604.1",
            SignInMethod.Password,
            Start);
        PushContent Notice(NewSignIn signIn, CultureInfo culture) =>
            PushTexts.Compose(new PushNotice(PushTopic.NewSignIn, [Guid.NewGuid()]) { SignIn = signIn }, culture, Istanbul, Grace);

        var turkish = Notice(phone, Turkish);
        var english = Notice(phone, English);

        turkish.Title.Should().Be("Yeni cihazdan giriş: Safari · iPhone");
        turkish.Body.Should().Be("21 Eki Çar 14:00, parolayla. Siz değilseniz profilinizden oturumunu kapatın.");
        english.Title.Should().Be("New sign-in: Safari · iPhone");
        english.Body.Should().Be("21 Oct Wed 14:00, with a password. Not you? Sign it out on your profile.");
        english.Url.Should().Be("/profile#sessions");
        english.Tag.Should().Be($"sign-in-{session}");

        var unknown = Notice(phone with { UserAgent = null, Method = SignInMethod.Passkey }, English);
        unknown.Title.Should().Be("New sign-in: an unknown browser");
        unknown.Body.Should().StartWith("21 Oct Wed 14:00, with a passkey.");
    }

    // ADR-0069: the message's resource name is the visitor's, its note their company, its times
    // when they arrived.
    [Fact]
    public void A_visitor_arriving_says_who_and_since_when_and_opens_the_visitors()
    {
        var arrived = Message(InboxMessageKind.VisitorArrived, senderName: null) with
        {
            ResourceName = "Ayşe Yılmaz",
            Note = "Acme",
            StartDateTime = Start,
            EndDateTime = Start,
        };

        var turkish = Compose(arrived, Turkish);
        var english = Compose(arrived, English);

        turkish.Title.Should().Be("Ziyaretçiniz geldi");
        turkish.Body.Should().Be("Ayşe Yılmaz (Acme), 14:00");
        english.Title.Should().Be("Your visitor is here");
        english.Body.Should().Be("Ayşe Yılmaz (Acme), 14:00");
        english.Url.Should().Be(PushTexts.VisitorsUrl);
        english.Tag.Should().Be($"inbox-{arrived.Id}");

        Compose(arrived with { Note = null }, English).Body.Should().Be("Ayşe Yılmaz, 14:00");
    }

    [Fact]
    public void A_booking_moved_off_a_closed_resource_says_from_where_to_where_and_why()
    {
        var moved = Message(InboxMessageKind.MovedByBlock, reason: "TV: the screen flickers") with
        {
            ResourceName = "Meeting Room A",
            FormerResourceName = "Meeting Room C",
        };

        var turkish = Compose(moved, Turkish);
        var english = Compose(moved, English);

        turkish.Title.Should().Be("Zeynep Kaya bir kaynağı kapattı; dahil olduğunuz bir rezervasyon taşındı");
        turkish.Body.Should().Be("Meeting Room C → Meeting Room A, 21 Eki Çar 14:00–15:00. TV: the screen flickers");
        english.Title.Should().Be("Zeynep Kaya closed a resource, so a booking you're on moved");
        english.Body.Should().Be("Meeting Room C → Meeting Room A, 21 Oct Wed 14:00–15:00. TV: the screen flickers");
        english.Url.Should().Be(PushTexts.InboxUrl);
    }

    [Fact]
    public void A_booking_the_office_closing_cancels_or_cuts_short_says_why()
    {
        var cancelled = Message(InboxMessageKind.CancelledByClosedDay, reason: "Republic Day") with { ResourceName = "Desk 4" };
        var shortened = Message(InboxMessageKind.ShortenedByClosedDay, reason: "Republic Day eve") with { ResourceName = "Desk 4" };

        Compose(cancelled, English).Title.Should().Be("Zeynep Kaya closed the office, so a booking you're on was cancelled");
        Compose(cancelled, English).Body.Should().Be("Desk 4, 21 Oct Wed 14:00–15:00. Republic Day");
        Compose(cancelled, Turkish).Title.Should().Be("Zeynep Kaya ofisi kapattı; dahil olduğunuz bir rezervasyon iptal edildi");
        Compose(shortened, English).Title.Should().Be("Zeynep Kaya closed the office early, so a booking you're on ends sooner");
        Compose(shortened, Turkish).Title.Should().Be("Zeynep Kaya ofisi erken kapattı; dahil olduğunuz bir rezervasyon daha erken bitiyor");
        Compose(shortened, Turkish).Body.Should().Be("Desk 4, 21 Eki Çar 14:00–15:00. Republic Day eve");
        Compose(shortened, English).Url.Should().Be(PushTexts.InboxUrl);
    }

    [Fact]
    public void A_morning_summary_tells_the_day_ahead_on_the_offices_clock()
    {
        // 09:00-18:00 and 10:00-11:00 in Istanbul, with two more, four of the team in and a visitor.
        var summary = new MorningSummary(
            [new SummaryBooking("Desk 3-02", Start.AddHours(-5), Start.AddHours(4)), new SummaryBooking("Board Room", Start.AddHours(-4), Start.AddHours(-3))],
            MoreBookings: 2,
            TeamIn: 4,
            Visitors: 1);
        var notice = new PushNotice(PushTopic.MorningSummary, [Guid.NewGuid()]) { Summary = summary };

        var english = PushTexts.Compose(notice, English, Istanbul, Grace);
        var turkish = PushTexts.Compose(notice, Turkish, Istanbul, Grace);

        english.Title.Should().Be("Today at the office");
        english.Body.Should().Be(
            "09:00–18:00 Desk 3-02 · 10:00–11:00 Board Room · +2 more · Your team in the office: 4 · Visitors you're expecting: 1");
        english.Url.Should().Be(PushTexts.DashboardUrl);
        english.Tag.Should().Be("morning-summary");
        turkish.Title.Should().Be("Bugün ofiste");
        turkish.Body.Should().Be(
            "09:00–18:00 Desk 3-02 · 10:00–11:00 Board Room · +2 rezervasyon daha · Ofisteki ekip arkadaşlarınız: 4 · Beklediğiniz ziyaretçiler: 1");
    }

    [Fact]
    public void A_morning_summary_leaves_out_what_there_is_none_of_and_says_when_the_office_closes_early()
    {
        var summary = new MorningSummary([], 0, 0, Visitors: 2, ClosesAt: new TimeOnly(13, 0), ClosedFor: "Republic Day Eve");
        var notice = new PushNotice(PushTopic.MorningSummary, [Guid.NewGuid()]) { Summary = summary };

        PushTexts.Compose(notice, English, Istanbul, Grace).Body
            .Should().Be("Visitors you're expecting: 2 · The office closes at 13:00: Republic Day Eve");
        PushTexts.Compose(notice, Turkish, Istanbul, Grace).Body
            .Should().Be("Beklediğiniz ziyaretçiler: 2 · Ofis 13:00 itibarıyla kapanıyor: Republic Day Eve");
    }
}
