using FluentAssertions;
using SmartDesk.Application.Features.Inbox.Common;
using SmartDesk.Application.Features.Notifications.Common;
using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Tests.Notifications;

// Which notices reach someone's devices, by the kinds they chose and their quiet hours (ADR-0072).
public sealed class NotificationGroupsTests
{
    private static readonly TimeOnly Noon = new(12, 0);

    private static PushNotice Notice(PushTopic topic) => new(topic, [Guid.NewGuid()]);

    private static PushNotice Message(InboxMessageKind kind) => new(PushTopic.InboxMessage, [Guid.NewGuid()])
    {
        Message = new InboxMessageDto(
            Guid.NewGuid(), Guid.NewGuid(), kind, Guid.NewGuid(), Guid.NewGuid(),
            "Board Room", DateTime.UtcNow, DateTime.UtcNow.AddHours(1), null, null, DateTime.UtcNow, null),
    };

    [Theory]
    [InlineData(PushTopic.MorningSummary, NotificationGroup.MorningSummary)]
    [InlineData(PushTopic.StartingSoon, NotificationGroup.Reminders)]
    [InlineData(PushTopic.ReleaseWarning, NotificationGroup.Reminders)]
    [InlineData(PushTopic.Released, NotificationGroup.Reminders)]
    [InlineData(PushTopic.EndingSoon, NotificationGroup.Reminders)]
    [InlineData(PushTopic.Announcement, NotificationGroup.Announcements)]
    public void Each_topic_is_in_its_kind(PushTopic topic, NotificationGroup group) =>
        NotificationGroups.Of(Notice(topic)).Should().Be(group);

    [Theory]
    [InlineData(PushTopic.NewSignIn)]
    [InlineData(PushTopic.Test)]
    public void Whats_about_the_account_itself_is_in_none(PushTopic topic) =>
        NotificationGroups.Of(Notice(topic)).Should().BeNull();

    [Theory]
    [InlineData(InboxMessageKind.MeetingInvitation, NotificationGroup.Meetings)]
    [InlineData(InboxMessageKind.MeetingExtended, NotificationGroup.Meetings)]
    [InlineData(InboxMessageKind.SeriesDeclined, NotificationGroup.Meetings)]
    [InlineData(InboxMessageKind.VisitorArrived, NotificationGroup.Visitors)]
    [InlineData(InboxMessageKind.BookingApproved, NotificationGroup.Bookings)]
    [InlineData(InboxMessageKind.ApprovalRequested, NotificationGroup.Bookings)]
    [InlineData(InboxMessageKind.MovedByBlock, NotificationGroup.Bookings)]
    [InlineData(InboxMessageKind.CancelledByClosedDay, NotificationGroup.Bookings)]
    [InlineData(InboxMessageKind.WaitlistBooked, NotificationGroup.Bookings)]
    [InlineData(InboxMessageKind.IssueResolved, NotificationGroup.Bookings)]
    public void Each_message_is_in_its_kind(InboxMessageKind kind, NotificationGroup group) =>
        NotificationGroups.Of(Message(kind)).Should().Be(group);

    [Fact]
    public void Every_message_kind_is_in_some_kind()
    {
        foreach (var kind in Enum.GetValues<InboxMessageKind>())
        {
            NotificationGroups.Of(Message(kind)).Should().NotBeNull(kind.ToString());
        }
    }

    [Fact]
    public void Someone_who_never_chose_gets_everything_at_any_hour()
    {
        foreach (var topic in Enum.GetValues<PushTopic>().Where(t => t != PushTopic.InboxMessage))
        {
            NotificationGroups.Allows(null, Notice(topic), new TimeOnly(3, 0)).Should().BeTrue(topic.ToString());
        }

        NotificationGroups.Allows(new NotificationPreferences(), Message(InboxMessageKind.MeetingInvitation), Noon)
            .Should().BeTrue("a row as it starts out is everything, too");
    }

    [Fact]
    public void A_kind_turned_off_stops_its_notices_and_only_those()
    {
        var preferences = new NotificationPreferences { Meetings = false, Reminders = false };

        NotificationGroups.Allows(preferences, Message(InboxMessageKind.MeetingInvitation), Noon).Should().BeFalse();
        NotificationGroups.Allows(preferences, Notice(PushTopic.StartingSoon), Noon).Should().BeFalse();
        NotificationGroups.Allows(preferences, Message(InboxMessageKind.BookingApproved), Noon).Should().BeTrue();
        NotificationGroups.Allows(preferences, Notice(PushTopic.Announcement), Noon).Should().BeTrue();
        NotificationGroups.Allows(preferences, Notice(PushTopic.MorningSummary), Noon).Should().BeTrue();
    }

    [Fact]
    public void Turning_every_kind_off_still_leaves_whats_about_the_account()
    {
        var preferences = new NotificationPreferences
        {
            MorningSummary = false, Reminders = false, Meetings = false, Bookings = false, Visitors = false, Announcements = false,
        };

        NotificationGroups.Allows(preferences, Notice(PushTopic.NewSignIn), Noon).Should().BeTrue();
        NotificationGroups.Allows(preferences, Notice(PushTopic.Test), Noon).Should().BeTrue();
        NotificationGroups.Allows(preferences, Message(InboxMessageKind.VisitorArrived), Noon).Should().BeFalse();
    }

    [Theory]
    [InlineData("22:00", true)]
    [InlineData("23:59", true)]
    [InlineData("00:00", true)]
    [InlineData("06:59", true)]
    [InlineData("07:00", false)]
    [InlineData("12:00", false)]
    [InlineData("21:59", false)]
    public void Quiet_hours_can_run_past_midnight(string time, bool quiet) =>
        new NotificationPreferences { QuietFrom = new TimeOnly(22, 0), QuietUntil = new TimeOnly(7, 0) }
            .IsQuietAt(TimeOnly.Parse(time)).Should().Be(quiet);

    [Theory]
    [InlineData("12:00", true)]
    [InlineData("12:45", true)]
    [InlineData("13:00", false)]
    [InlineData("11:59", false)]
    public void Quiet_hours_can_be_within_the_day(string time, bool quiet) =>
        new NotificationPreferences { QuietFrom = new TimeOnly(12, 0), QuietUntil = new TimeOnly(13, 0) }
            .IsQuietAt(TimeOnly.Parse(time)).Should().Be(quiet);

    [Fact]
    public void In_quiet_hours_only_whats_about_the_account_comes()
    {
        var preferences = new NotificationPreferences { QuietFrom = new TimeOnly(22, 0), QuietUntil = new TimeOnly(7, 0) };
        var night = new TimeOnly(23, 30);

        NotificationGroups.Allows(preferences, Notice(PushTopic.StartingSoon), night).Should().BeFalse();
        NotificationGroups.Allows(preferences, Message(InboxMessageKind.MeetingInvitation), night).Should().BeFalse();
        NotificationGroups.Allows(preferences, Notice(PushTopic.NewSignIn), night).Should().BeTrue();
        NotificationGroups.Allows(preferences, Notice(PushTopic.StartingSoon), new TimeOnly(7, 0)).Should().BeTrue();
    }
}
