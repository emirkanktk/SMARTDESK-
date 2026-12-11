namespace SmartDesk.Domain.Enums;

// The kinds of notification someone can choose to have on their devices or not (ADR-0072). What's
// about their account itself - a sign-in on a browser new to it (ADR-0062), the test they asked
// for - is in none of them: it always comes.
public enum NotificationGroup
{
    // Each working day's summary of the day ahead.
    MorningSummary,

    // Before a booking starts, before it's released for want of a check-in, its release, and the
    // question before it ends.
    Reminders,

    // Invitations to meetings and series, their changes, and people's answers.
    Meetings,

    // What others did to the person's bookings and requests: an approval or a refusal, a place
    // closed or moved, a day the office is closed, a time from the waiting list, a problem they
    // reported fixed; and, for an Admin, a booking waiting for their approval.
    Bookings,

    // A visitor they're hosting has arrived.
    Visitors,

    // News for the whole office from its Admins.
    Announcements,
}
