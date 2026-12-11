# SmartDesk Data Model

## Entities

### ApplicationUser (`SmartDesk.Infrastructure.Identity`, extends `IdentityUser<Guid>`)

| Field | Type | Notes |
|---|---|---|
| Id | Guid | Identity's own key |
| FirstName | string | |
| LastName | string | |
| Email | string | Identity-managed, unique |
| Status | AccountStatus | `Active` (0), `PendingApproval` (1), `Disabled` (2). Only `Active` accounts can sign in or use a token (ADR-0020). Existing accounts became `Active`. |
| ManagerId | Guid? | FK → `ApplicationUser.Id` (restrict delete). Set only for an `Employee` in a Manager's team. |
| CreatedAt | DateTime (UTC) | when the account was made; existing accounts got the migration's time |
| MustChangePassword | bool | the password was chosen by an Admin or Manager; the owner must replace it before anything else (ADR-0021) |
| Language | string? (max 8) | `en` or `tr`: the language the user last signed in with, which their emails are written in. Null for an account that hasn't signed in since the column was added (ADR-0023). |
| (roles) | — | assigned via `AspNetUserRoles`, one of `Roles.Admin` / `Roles.Manager` / `Roles.Employee` |

### UserSession (`SmartDesk.Infrastructure.Identity`, ADR-0026)

A sign-in session. The refresh token itself is never stored.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | the session id, in every access token issued under it (`sess`) |
| UserId | Guid | FK → `ApplicationUser.Id` (cascade delete) |
| TokenHash | string (64) | SHA-256 of the current refresh token, hex; unique |
| PreviousTokenHash | string? (64) | the one the last renewal replaced, accepted for `Sessions:ReuseGraceSeconds` after `RotatedAt` |
| RotatedAt | DateTime? (UTC) | when the refresh token was last replaced |
| SessionStamp | string (32) | the account's security-stamp digest when the session began; a password change ends it |
| CreatedAt | DateTime (UTC) | |
| ExpiresAt | DateTime (UTC) | moves forward with every renewal (`Sessions:IdleDays`), up to `AbsoluteExpiresAt` |
| AbsoluteExpiresAt | DateTime (UTC) | `CreatedAt` + `Sessions:MaxDays` |
| RevokedAt | DateTime? (UTC) | set on sign-out, on a password change, when the user signs that device out from another (ADR-0061), or when a replaced token is used again |
| SignInMethod | string? (16) | `Password` or `Passkey`: how the session began (ADR-0061); null for one from before |
| UserAgent | string? (512) | the browser's own User-Agent when it signed in, cut at 512 characters (ADR-0061) |

A user's sessions that ended or expired more than `Sessions:MaxDays` ago are deleted when
they next sign in.

### KnownDevice (`SmartDesk.Infrastructure.Identity`, ADR-0062)

A browser an account has signed in on, so that a sign-in on one it hasn't is told to its owner.
The browser holds a random token in its `smartdesk_device` cookie; the token itself is never
stored. A browser several accounts signed in on has a row for each, with the same hash.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| UserId | Guid | FK → `ApplicationUser.Id` (cascade delete) |
| TokenHash | string (64) | SHA-256 of the browser's token, hex; unique with `UserId` |
| FirstSeenAt | DateTime (UTC) | its first sign-in for this account |
| LastSeenAt | DateTime (UTC) | its latest sign-in for this account |

A user's browsers not seen for 400 days, as long as the cookie lasts, are deleted when they next
sign in.

### Passkey (`AspNetUserPasskeys`, ASP.NET Core Identity's own, ADR-0057)

A passkey someone signs in with, as Identity keeps it (`IdentityUserPasskey<Guid>`, version 3 of
its schema). Only the public key: the private key never leaves the device.

| Field | Type | Notes |
|---|---|---|
| CredentialId | byte[] (max 1024) | key: the id the device gave the passkey |
| UserId | Guid | FK → `ApplicationUser.Id` (cascade delete) |
| Data | jsonb | what Identity keeps of it: the public key, the owner's name for it, when it was made, the signature counter, its transports, whether the device verified the person, whether it can be and is backed up (synced), and the attestation and client data it was made with |

At most 10 per account (`PasskeyRules.MaxPerUser`). Version 3 of Identity's schema also gave a
length to a few of its columns SmartDesk doesn't use: `AspNetUserLogins.LoginProvider` and
`ProviderKey` and `AspNetUserTokens.LoginProvider` and `Name` (128), `AspNetUsers.PhoneNumber`
(256).

### ResourceType

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| Name | string | unique. Seeded by migration: Meeting Room, Desk, Company Car, Projector, Camera |
| MaxDurationMinutes | int? | the longest a booking of the kind may last (ADR-0046); null: unset |
| MaxDaysAhead | int? | how many days after today a booking may start, 0 for today only; null: unset |
| MaxActivePerUser | int? | how many bookings of the kind one person may have that haven't ended; null: no limit |
| OfficeHoursOnly | bool | booked within the office's hours only; false by default |
| RequiresApproval | bool | a booking waits for an Admin's approval, unless an Admin makes it (ADR-0049); false by default |

### OfficeHours

When the office is open (ADR-0046): one row, seeded by migration, which an Admin changes.

| Field | Type | Notes |
|---|---|---|
| Id | int | always 1 |
| TimeZone | string | IANA, max 100; seeded `Europe/Istanbul` |
| OpensAt | time | on the quarter hour; seeded 09:00 |
| ClosesAt | time | after `OpensAt`, the same day; seeded 18:00 |
| Workdays | int | flags, Monday = 1 to Sunday = 64, at least one; seeded Monday to Friday (31) |

### ClosedDay (ADR-0071)

A day the office is closed - a public holiday, or any other an Admin closes - on the office's
calendar: shut from its midnight, or `ClosesAt`, to the next midnight. Nothing is booked then.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | key |
| Date | date | the office's date, unique |
| Name | string (150) | why: "Republic Day" |
| ClosesAt | time? | on a day it closes early, from when: after midnight, on the quarter hour; null: all day |
| CreatedByUserId | Guid? | the Admin who closed it, with no FK across the Identity boundary |
| CreatedAt | DateTime | UTC |

### Resource

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| Name | string | |
| ResourceTypeId | Guid | FK → ResourceType |
| Capacity | int | |
| Location | string | e.g. "2nd Floor" |
| Status | ResourceStatus | Active / Inactive / Maintenance |
| Description | string? | |
| CheckInRequired | bool | bookings must be checked in at the door with its QR code, or they're released (ADR-0030) |
| CheckInCode | string | the secret in its QR code: 32 hex digits, random, required. Only those who may edit the resource see it; replacing it retires the printed code |
| DoorScreenTokenHash | string? (64) | SHA-256 of the door screen's token, as hex; while set, only the screen's changing code checks in (ADR-0034), and it keys that code (ADR-0039) |
| DoorScreenSetUpAt | DateTime? | when that screen was set up |
| MapX, MapY | double? | where it is on its floor's plan (ADR-0041): fractions of the plan's width and height from its left and top edges, 0 to 1, both set or neither. Null until placed; cleared when its Location changes |

### ResourceFeature

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| ResourceId | Guid | FK → Resource, cascade delete |
| Name | string | e.g. "TV", "Video Conference" |

### Reservation

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| ResourceId | Guid | FK → Resource, cascade delete |
| UserId | Guid | references ApplicationUser.Id (no FK constraint across the Identity boundary by design - see below) |
| StartDateTime | DateTime | |
| EndDateTime | DateTime | must be > StartDateTime |
| Status | ReservationStatus | Confirmed (0) / Cancelled (1) / Pending (2): waiting for an Admin's approval, which holds its time like a booking (ADR-0049) |
| Note | string? | |
| ReminderMinutes | int? | remind the owner this many minutes before the start: 5, 15, 30 or 60; null = no reminder (ADR-0018) |
| ReminderSentAt | DateTime? | when that reminder went out; cleared when the start or `ReminderMinutes` changes. A partial index on `StartDateTime` covers the rows still waiting for one |
| CheckInRequired | bool | whether its resource asked for a check-in when it was booked, or last moved to a new start or another resource (ADR-0030) |
| CheckedInAt | DateTime? | when the owner checked in; cleared when the start or the resource changes |
| ReleasedAt | DateTime? | when it was released because nobody checked in; `Status` is then `Cancelled` |
| EndingSoonSentAt | DateTime? | when its owner was asked whether it needs longer; cleared when the end moves (ADR-0033) |
| CheckedInByUserId | Guid? | who checked it in: the owner or someone invited; cleared with `CheckedInAt` (ADR-0034) |
| ReleaseWarningSentAt | DateTime? | when the owner and those invited were warned, five minutes before the release (ADR-0034) |
| SeriesId | Guid? | FK → `ReservationSeries.Id` (restrict), indexed: the repeating booking it's one date of (ADR-0035) |
| RequestedAt | DateTime? | when it last went to an Admin for approval, on being asked for or moved (ADR-0049); null for a booking that never needed it |
| DecidedAt | DateTime? | when an Admin approved or declined it, or it lapsed at its start still waiting; cleared when it's asked for again |
| DecidedByUserId | Guid? | the Admin who decided; null while it waits and when it lapsed |
| DeclineReason | string? (500) | why it was declined, for its owner |

`Reservation.UserId` is stored as a plain `Guid`, not an EF navigation to `ApplicationUser`,
because `SmartDeskDbContext` treats Identity's own tables as belonging to the Identity
schema it manages; a direct FK is unnecessary since Identity guarantees the user row
exists at reservation-creation time, and the query direction we need (reservations for the
current user) is fully satisfiable filtering by a scalar `UserId`.

### ReservationSeries

A booking that repeats (ADR-0035): the rule it was made with, never edited. Each date is a
`Reservation` pointing here.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| UserId | Guid | who made it, the owner of every date; no FK across the Identity boundary |
| Frequency | RecurrenceFrequency | Daily / Weekly |
| Interval | int | every 1 to 4 days or weeks (check constraint) |
| DaysOfWeek | WeekDays | the days of a weekly series, as flags (Monday = 1 ... Sunday = 64); none for a daily one |
| Until | DateOnly | the last day it may come back on, inclusive, in its time zone |
| TimeZone | string (100) | IANA id the dates were worked out in |
| CreatedAt | DateTime | |

### ReservationAttendee

Someone invited to a booking (ADR-0032). Key (`ReservationId`, `UserId`).

| Field | Type | Notes |
|---|---|---|
| ReservationId | Guid | FK → `Reservation.Id`, cascade delete |
| UserId | Guid | an account id; no FK across the Identity boundary. Indexed, for "the meetings I'm invited to" |
| Response | AttendeeResponse | Pending / Accepted / Declined; back to Pending when the meeting gets a new start or another resource |
| RespondedAt | DateTime? | when they answered |
| DeclineReason | string? (500) | why they can't come; for the organizer only, never in a reservation response |

### InboxMessage

A message in someone's inbox (ADR-0032). It keeps its own copy of the meeting, so it outlives
the booking it's about.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | version 7, so ids sort like `CreatedAt` |
| RecipientId | Guid | an account id; no FK across the Identity boundary |
| Kind | InboxMessageKind | MeetingInvitation / MeetingChanged / MeetingCancelled / MeetingUninvited / MeetingAccepted / MeetingDeclined / MeetingExtended (ADR-0033) / SeriesInvitation / SeriesCancelled / SeriesAccepted / SeriesDeclined (ADR-0035) / IssueResolved (ADR-0037) / CancelledByBlock (ADR-0038) / WaitlistBooked (ADR-0043) / ApprovalRequested / BookingApproved / BookingDeclined / ApprovalLapsed (ADR-0049) / VisitorArrived (ADR-0069: the visitor's name as `ResourceName`, their company as `Note`, both times when they arrived) / MovedByBlock (ADR-0070: `ResourceName` is where the booking is now) |
| SenderId | Guid? | who caused it; null for a release |
| ReservationId | Guid? | FK → `Reservation.Id`, set null when the booking is deleted |
| ResourceName | string (200) | the meeting when the message was sent: the room's name, |
| StartDateTime, EndDateTime | DateTime | its times, |
| Note | string? (500) | and the organizer's note |
| Reason | string? (500) | why someone can't come, in a MeetingDeclined or SeriesDeclined; the block's reason in a CancelledByBlock or MovedByBlock; why an Admin declined, in a BookingDeclined |
| FormerResourceName | string? (200) | for a MovedByBlock message: where the booking was before its resource closed (ADR-0070, migration `AddMovedBookings`) |
| SeriesId | Guid? | FK → `ReservationSeries.Id` (set null), for a Series* message: which series; its times are then the first date it covers |
| IssueCategory | IssueCategory? | for an IssueResolved message: what the problem was. Its times are then when it was reported and resolved, and its note what the reporter wrote |
| CreatedAt | DateTime | |
| ReadAt | DateTime? | null while unread |

### ResourceTeam

A team a resource belongs to (ADR-0022). Key (`ResourceId`, `TeamId`).

| Field | Type | Notes |
|---|---|---|
| ResourceId | Guid | FK → `Resource.Id`, cascade delete |
| TeamId | Guid | the team's Manager account id; no FK across the Identity boundary. Indexed |

A resource with no rows here is shared by everyone.

### ResourcePhoto

A resource's photo (ADR-0027). At most one per resource, keyed by it.

| Field | Type | Notes |
|---|---|---|
| ResourceId | Guid | key, and FK → `Resource.Id`, cascade delete |
| ContentType | string | `image/jpeg`, `image/png` or `image/webp`, recognised from the first bytes when it was uploaded; max 32 |
| Data | byte[] | the image, at most 2 MB (`bytea`) |
| UpdatedAt | DateTime | UTC, when it was last set. Resource responses carry it as `photoUpdatedAt`, and the app uses it to tell a new photo from one it already has |

A resource without a row here shows its type's picture, which ships with the app.

### FloorPlan

The drawing of one floor (ADR-0041), uploaded by an Admin. A floor is a `Resource.Location`: the
resources that share one are on it.

| Field | Type | Notes |
|---|---|---|
| Location | string | key, max 200, as the resources spell it ("5th Floor"). No foreign key: a plan may come before its resources |
| ContentType | string | `image/jpeg`, `image/png` or `image/webp`, recognised from the first bytes; max 32 |
| Data | byte[] | the image, at most 2 MB and 4096 pixels a side (`bytea`) |
| Width, Height | int | in pixels, read from its header when it was uploaded |
| UpdatedAt | DateTime | UTC, when it was last set |

### ResourceBlock

| Field | Type | Notes |
|---|---|---|
| Id | Guid | |
| ResourceId | Guid | FK → Resource, cascade delete |
| StartDateTime | DateTime | UTC |
| EndDateTime | DateTime | must be > StartDateTime |
| Reason | string | required, max 200 - shown to anyone whose booking the block refuses |
| CreatedByUserId | Guid | the admin who created it (scalar, like `Reservation.UserId`) |

### WaitlistEntry

Someone waiting for a resource at a time that's taken (ADR-0043). When the time frees up it's
booked for whoever joined first, and the entry is deleted.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | version 7 |
| ResourceId | Guid | FK → `Resource.Id`, cascade delete |
| UserId | Guid | who's waiting; an account id, like `Reservation.UserId` |
| StartDateTime | DateTime | UTC |
| EndDateTime | DateTime | must be > StartDateTime |
| CreatedAt | DateTime | UTC, when they joined: the line's order |

### IssueReport

A problem someone reported at a resource (ADR-0037).

| Field | Type | Notes |
|---|---|---|
| Id | Guid | version 7 |
| ResourceId | Guid | FK → `Resource.Id`, cascade delete |
| ReportedByUserId | Guid | an account id; no FK across the Identity boundary |
| Category | IssueCategory | Display / Projector / AudioVideo / AirConditioning / Cleaning / Furniture / Other |
| Description | string (500) | required: what's wrong |
| IsBlocking | bool | the resource can't be used until it's fixed; such reports come first in the list |
| Status | IssueStatus | Open / InProgress / Resolved. Resolved is final |
| CreatedAt | DateTime | UTC |
| ResolvedAt | DateTime? | UTC, set when it becomes Resolved |

### IssueReportPhoto

The photo of a reported problem, at most one per report and keyed by it. In a table of its own,
so lists of reports never load it.

| Field | Type | Notes |
|---|---|---|
| IssueReportId | Guid | key, and FK → `IssueReport.Id`, cascade delete |
| ContentType | string | `image/jpeg`, `image/png` or `image/webp`, recognised from the first bytes when it was uploaded; max 32 |
| Data | byte[] | the image, at most 2 MB (`bytea`) |

### CalendarFeed

Someone's personal calendar link, which a calendar app subscribes to (ADR-0048). One per
account; a new link replaces the old. The link's token is given out once and kept only as its
hash, like a door screen's.

| Field | Type | Notes |
|---|---|---|
| UserId | Guid | key: the account it's for, with no FK across the Identity boundary |
| TokenHash | string (64) | SHA-256 of the link's token, as hex; unique |
| CreatedAt | DateTime | UTC, when this link was made |
| LastFetchedAt | DateTime? | UTC, when a calendar app last fetched it; null until one has |

### PushSubscription

A phone or browser that turned notifications on (ADR-0056): the address of its push service and
the keys a notification is encrypted with for it. One row per device; the account is whoever
turned them on there last.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | key |
| UserId | Guid | the account it notifies, with no FK across the Identity boundary |
| Endpoint | string (2048) | the device's address at its push service, Apple's, Google's, Microsoft's or Mozilla's; unique |
| P256dh | string (100) | the device's P-256 public key, base64url |
| Auth | string (32) | the device's authentication secret, base64url |
| SavedAt | DateTime | UTC, when notifications were last turned on there, or found on by its profile page |

### LobbyScreen (ADR-0064)

A screen in the office showing its rooms, its free desks and how many are in, with nobody signed
in on it. It proves itself with a token of its own, which is never stored: only its hash.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | key |
| Name | string (60) | what the Admins call it: "Entrance" |
| Location | string? (200) | the floor it shows, a resources' `Location`; null for the whole office |
| TokenHash | string (64) | SHA-256 of the screen's token, hex; unique |
| CreatedAt | DateTime | UTC |
| LastSeenAt | DateTime? | UTC, when it last asked, noted once a minute at most; null until it's opened |

### Announcement (ADR-0065)

News for the whole office from its Admins, on everyone's dashboard and on the lobby screens from
when it's posted until it ends.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | key |
| Title | string (100) | one line: "Breakfast on Friday" |
| Body | string? (1000) | a few lines more, or none |
| Tone | AnnouncementTone | its look, kept by name: `Info` (news), `Good` (good news), `Warning` (a heads-up) |
| CreatedAt | DateTime | UTC, when it was posted, and so when it starts showing |
| EndsAt | DateTime | UTC, when it stops showing: later than `CreatedAt`, 60 days after it at most |
| CreatedByUserId | Guid? | the Admin who posted it, with no FK across the Identity boundary |

### Visit (ADR-0069)

Someone from outside the office coming to see someone in it. Their host registers them and hands
them a link of their own, which proves itself with a token that is never stored: only its hash.
With it the visitor says they've arrived, and their host is told. Not in the history (ADR-0052);
deleted 30 days after `ExpectedAt`, the visitor's name with it.

| Field | Type | Notes |
|---|---|---|
| Id | Guid | key |
| HostUserId | Guid | whose guest they are, with no FK across the Identity boundary |
| VisitorName | string (100) | one line: "Deniz Kaya" |
| VisitorCompany | string? (100) | one line, or none |
| ExpectedAt | DateTime | UTC, when they're expected: from an hour before it's registered to 90 days after |
| Note | string? (500) | for the visitor, on their invitation: where to come, whom to ask for |
| WelcomeOnLobby | bool | the lobby screens greet them by first name when they arrive, with their host's |
| TokenHash | string (64) | SHA-256 of the link's token, hex |
| CreatedAt | DateTime | UTC |
| ArrivedAt | DateTime? | UTC, when they arrived, written once; null until then |
| LeftAt | DateTime? | UTC, when they left; only after `ArrivedAt` |

### NotificationPreferences (ADR-0072)

Which kinds of notification someone wants on their devices, and the hours none comes. One row an
account, made the first time they save; without one, every kind comes at any hour. Not in the
history (ADR-0052), like the devices themselves.

| Field | Type | Notes |
|---|---|---|
| UserId | Guid | key: the account, with no FK across the Identity boundary |
| MorningSummary | bool | each working day's summary |
| Reminders | bool | before a booking starts, its release warning, the release, before it ends |
| Meetings | bool | invitations, a meeting's or a series' changes, the answers |
| Bookings | bool | the rest of the inbox: approvals, cancellations, moves, the waiting list |
| Visitors | bool | a visitor of theirs has arrived |
| Announcements | bool | an Admin's announcement |
| QuietFrom | time? | quiet hours' start, on the office's clock, on the quarter hour |
| QuietUntil | time? | their end, not itself quiet; before `QuietFrom` when they run past midnight |
| UpdatedAt | DateTime | UTC |

### MorningSummaryDay (ADR-0072)

A day the morning summary went out: the key makes it once a day, whichever server sends it.

| Field | Type | Notes |
|---|---|---|
| Date | date | key: the office's date |
| SentAt | DateTime | UTC, when it was claimed |
| Recipients | int | how many it went to |

## Relationships

Solid lines are foreign keys in the database. Dotted lines are account ids kept as plain values,
with no foreign key across the Identity boundary (see `Reservation.UserId` above). Only the
keys and the fields that explain a relationship are drawn; the tables above have the rest.

```mermaid
erDiagram
    ApplicationUser {
        uuid Id PK
        string Email UK
        string FirstName
        string LastName
        int Status "Active, PendingApproval, Disabled"
        uuid ManagerId FK "an Employee's manager"
    }
    UserSession {
        uuid Id PK
        uuid UserId FK
        string TokenHash UK "SHA-256 of the refresh token"
        datetime ExpiresAt
        string UserAgent "the browser it signed in on"
    }
    KnownDevice {
        uuid Id PK
        uuid UserId FK
        string TokenHash "SHA-256 of the browser's token"
        datetime LastSeenAt
    }
    AspNetUserPasskeys {
        bytea CredentialId PK
        uuid UserId FK
        jsonb Data "public key, name, counter"
    }
    ResourceType {
        uuid Id PK
        string Name UK
        int MaxDurationMinutes "null: unset"
        int MaxDaysAhead "null: unset"
        int MaxActivePerUser "null: no limit"
        bool OfficeHoursOnly
        bool RequiresApproval
    }
    OfficeHours {
        int Id PK "always 1"
        string TimeZone
        time OpensAt
        time ClosesAt
        int Workdays "Monday = 1 ... Sunday = 64"
    }
    ClosedDay {
        uuid Id PK
        date Date UK
        string Name
        time ClosesAt "null: all day"
    }
    Resource {
        uuid Id PK
        uuid ResourceTypeId FK
        string Name
        int Capacity
        int Status "Active, Inactive, Maintenance"
        bool CheckInRequired
        string DoorScreenTokenHash "null without a door screen"
    }
    ResourceFeature {
        uuid Id PK
        uuid ResourceId FK
        string Name
    }
    ResourceTeam {
        uuid ResourceId PK, FK
        uuid TeamId PK "a Manager's account id"
    }
    ResourcePhoto {
        uuid ResourceId PK, FK
        string ContentType
        bytes Data "at most 2 MB"
    }
    ResourceBlock {
        uuid Id PK
        uuid ResourceId FK
        datetime StartDateTime
        datetime EndDateTime
        string Reason
    }
    Reservation {
        uuid Id PK
        uuid ResourceId FK
        uuid UserId "the owner"
        uuid SeriesId FK "null for a booking on its own"
        datetime StartDateTime
        datetime EndDateTime
        int Status "Confirmed, Cancelled, Pending"
        bool CheckInRequired
        datetime CheckedInAt
    }
    ReservationSeries {
        uuid Id PK
        uuid UserId "the owner"
        int Frequency "Daily, Weekly"
        int Interval "1 to 4"
        int DaysOfWeek "flags"
        date Until
        string TimeZone
    }
    ReservationAttendee {
        uuid ReservationId PK, FK
        uuid UserId PK "who is invited"
        int Response "Pending, Accepted, Declined"
    }
    InboxMessage {
        uuid Id PK
        uuid RecipientId "whose inbox"
        int Kind
        uuid ReservationId FK "null once it's gone"
        uuid SeriesId FK "for Series messages"
        string ResourceName "the meeting as it was"
    }
    IssueReport {
        uuid Id PK
        uuid ResourceId FK
        uuid ReportedByUserId "who reported it"
        int Category
        int Status "Open, InProgress, Resolved"
        bool IsBlocking
    }
    IssueReportPhoto {
        uuid IssueReportId PK, FK
        string ContentType
        bytes Data "at most 2 MB"
    }
    WaitlistEntry {
        uuid Id PK
        uuid ResourceId FK
        uuid UserId "who waits"
        datetime StartDateTime
        datetime EndDateTime
        datetime CreatedAt "the order of the line"
    }
    CalendarFeed {
        uuid UserId PK "the account it's for"
        string TokenHash UK "SHA-256 of the link's token"
        datetime LastFetchedAt
    }
    PushSubscription {
        uuid Id PK
        uuid UserId "the account it notifies"
        string Endpoint UK "its push service's address"
        datetime SavedAt
    }
    LobbyScreen {
        uuid Id PK
        string Name
        string Location "the floor it shows, or none"
        string TokenHash UK "SHA-256 of its token"
    }
    Announcement {
        uuid Id PK
        string Title
        string Tone "Info, Good or Warning"
        datetime EndsAt "when it stops showing"
        uuid CreatedByUserId "the Admin who posted it"
    }
    Visit {
        uuid Id PK
        uuid HostUserId "whose guest they are"
        string VisitorName
        datetime ExpectedAt
        string TokenHash "SHA-256 of its link's token"
        datetime ArrivedAt "when they arrived, or none"
    }
    NotificationPreferences {
        uuid UserId PK "the account"
        bool MorningSummary
        time QuietFrom "quiet hours, or none"
        time QuietUntil
    }

    ApplicationUser |o--o{ ApplicationUser : manages
    ApplicationUser ||--o{ UserSession : "signs in with"
    ApplicationUser ||--o{ KnownDevice : "has signed in on"
    ApplicationUser ||--o{ AspNetUserPasskeys : "signs in with"
    ResourceType ||--o{ Resource : types
    Resource ||--o{ ResourceFeature : has
    Resource ||--o| ResourcePhoto : "pictured by"
    Resource ||--o{ ResourceTeam : "belongs to"
    Resource ||--o{ ResourceBlock : "blocked by"
    Resource ||--o{ Reservation : "booked by"
    Resource ||--o{ IssueReport : "has problems reported in"
    IssueReport ||--o| IssueReportPhoto : "pictured by"
    Resource ||--o{ WaitlistEntry : "waited for in"
    ReservationSeries |o--|{ Reservation : "dates of"
    Reservation ||--o{ ReservationAttendee : invites
    Reservation |o--o{ InboxMessage : "told about in"
    ReservationSeries |o--o{ InboxMessage : "told about in"
    ApplicationUser ||..o{ Reservation : owns
    ApplicationUser ||..o{ ReservationSeries : owns
    ApplicationUser ||..o{ ReservationAttendee : "invited as"
    ApplicationUser ||..o{ InboxMessage : receives
    ApplicationUser ||..o{ ResourceTeam : "manages the team of"
    ApplicationUser ||..o{ IssueReport : reports
    ApplicationUser ||..o{ WaitlistEntry : "waits in"
    ApplicationUser ||..o| CalendarFeed : "subscribes with"
    ApplicationUser ||..o{ PushSubscription : "is notified on"
    ApplicationUser |o..o{ Announcement : posts
    ApplicationUser ||..o{ Visit : "is visited in"
    ApplicationUser ||..o| NotificationPreferences : "chooses what comes in"
```

- A resource with no `ResourceTeam` rows is shared by everyone (ADR-0022).
- A reservation, a block or a series is never deleted, only cancelled or ended, so nothing
  cascades from them; a resource's own rows (features, photo, teams, blocks, reservations,
  problem reports, waiting list entries) go with it.

## Indexes

- `AspNetUsers(ManagerId)` - a Manager's team.
- `UserSessions(TokenHash)` - unique; `UserSessions(PreviousTokenHash)`, `UserSessions(UserId)` -
  finding the session a refresh token belongs to, and a user's open sessions.
- `KnownDevices(UserId, TokenHash)` - unique: whether an account knows the browser signing in,
  and an account's browsers (ADR-0062).
- `AspNetUserPasskeys(UserId)` - someone's passkeys, for their profile and the ones a new one
  mustn't repeat (ADR-0057). A sign-in finds its passkey by the key, `CredentialId`.
- `ResourceTypes(Name)` - unique.
- `ResourceBlocks(ResourceId, StartDateTime, EndDateTime)` - the "is this resource blocked for
  `[start, end)`?" check on every booking, and the calendar's range query.
- `Reservations(ResourceId, Status, StartDateTime, EndDateTime)` - composite index backing
  the overlap-check query every `CreateReservationCommand` runs (same resource, active
  reservations, does the new range intersect an existing one).
- `IX_Reservations_PendingReminders` on `Reservations(StartDateTime)`, only rows with a reminder
  still to send - what the reminder job scans every 30 seconds.
- `IX_Reservations_AwaitingApproval` on `Reservations(StartDateTime)`, only `Pending` rows - the Admins'
  list and the job that lets undecided requests lapse at their start (ADR-0049).
- `IX_Reservations_AwaitingCheckIn` on `Reservations(StartDateTime)`, only `Confirmed` rows that
  need a check-in nobody has made yet - what the release job scans every 30 seconds (ADR-0030).
- `ReservationAttendees(UserId)` - the meetings someone is invited to (ADR-0032).
- `InboxMessages(RecipientId, CreatedAt)` - someone's inbox, newest first; and
  `IX_InboxMessages_Unread` on `InboxMessages(RecipientId)`, only unread rows - the count the app
  asks for on every page.
- `IssueReports(ResourceId, Status, Category)` - "is this problem already reported here?" on every
  report, and the problems still open on a resource (ADR-0037); `IssueReports(CreatedAt)` - the
  list of reports, newest first.
- `WaitlistEntries(ResourceId, StartDateTime, EndDateTime)` - who waits for a time that just
  freed up; `WaitlistEntries(UserId)` - someone's own list (ADR-0043).
- `CalendarFeeds(TokenHash)` - unique: a calendar app's fetch finds its link by the hash of the
  token it presents (ADR-0048).
- `PushSubscriptions(Endpoint)` - unique: a device that turns notifications on again finds its
  row; `PushSubscriptions(UserId)` - someone's devices, when a notification goes out (ADR-0056).
- `LobbyScreens(TokenHash)` - unique: the screen a token belongs to, when it asks (ADR-0064).
- `Announcements(EndsAt)` - the ones still showing, for every dashboard and lobby screen
  (ADR-0065).
- `Visits(HostUserId, ExpectedAt)` - someone's own visitors, by time; `Visits(ExpectedAt)` - a
  day's for reception, and the old ones to delete; `Visits(ArrivedAt)` - the ones just arrived,
  for the lobby screens' welcome (ADR-0069). An invitation is found by its id, then its token's
  hash checked.
- `ClosedDays(Date)` - unique: one closed day a date, and the ones in a range (ADR-0071).

## Constraints

- `CK_Reservations_EndAfterStart` - `CHECK ("EndDateTime" > "StartDateTime")` (rule 2).
- `CK_ResourceBlocks_EndAfterStart` - the same check for blocks.
- `CK_WaitlistEntries_EndAfterStart` - and for waiting list entries.
- `CK_OfficeHours_Single` (`"Id" = 1`), `CK_OfficeHours_OpensBeforeCloses` and
  `CK_OfficeHours_Workdays` (1 to 127) - one row of office hours that make sense (ADR-0046).
- `CK_ClosedDays_ClosesAfterMidnight` - `ClosesAt` is null or after midnight: closed from
  midnight is closed all day (ADR-0071).
- `CK_NotificationPreferences_QuietHours` - quiet hours have both ends or neither, and don't
  end when they start (ADR-0072).
- `EX_Reservations_NoOverlap` - `EXCLUDE USING gist ("ResourceId" WITH =,
  tstzrange("StartDateTime", "EndDateTime", '[)') WITH &&) WHERE ("Status" IN (0, 2))`: no two
  reservations of one resource that hold their time - `Confirmed`, or `Pending` approval
  (ADR-0049) - may overlap (rule 1). The range is half-open,
  like `ReservationOverlap`. Requires the `btree_gist` extension; both are created in raw
  SQL by the `AddReservationOverlapConstraint` migration, since EF Core can't model an
  exclusion constraint, and `AddBookingApproval` widened it to `Pending`.

## Business rules (enforced in Application-layer handlers, backend-side - never frontend-only)

1. **No overlapping reservations for the same resource.** Two `Confirmed` reservations on
   the same `ResourceId` must not have intersecting `[StartDateTime, EndDateTime)` ranges.
   Example: existing `10:00–11:30`, new request `11:00–12:00` → rejected (ranges intersect).
   Ranges are half-open, so `10:00–11:00` and `11:00–12:00` do not overlap. The single
   definition lives in `SmartDesk.Domain.Rules.ReservationOverlap`, used by both the
   availability search and reservation creation.
2. `EndDateTime` must be strictly greater than `StartDateTime`.
3. A `Resource` with `Status` other than `Active` (`Inactive` or `Maintenance`) cannot be
   reserved. Changing a resource to `Inactive`/`Maintenance` stops new bookings but leaves
   its existing reservations in place; an admin cancels those individually if needed.
4. A reservation's owner can cancel or change their own reservation; `Admin` can manage any
   reservation. Cancelling is idempotent, and a reservation that has already ended can't
   be cancelled or changed. Once a reservation has started, only its end time and note can
   change; moving it in time or to another resource is checked like a new booking (rules
   1, 3, 6), ignoring its own current slot.
5. Concurrent requests for the same resource/time range must not both succeed - the
   overlap check has to hold under concurrent writes, not just sequentially. Enforced in
   two layers (ADR-0011): `CreateReservationCommand` locks the resource row for the
   duration of its transaction, so bookings of one resource run one at a time; and the
   `EX_Reservations_NoOverlap` exclusion constraint makes the database itself reject an
   overlapping `Confirmed` row, whatever wrote it.
6. A reservation cannot be created for a start time in the past (5 minutes of grace, so
   booking "from now" isn't rejected by clock drift). A reservation lasts at most 31 days.
7. A resource can't be booked, or a reservation moved, into a window covered by a
   `ResourceBlock`. A block can't be created over `Confirmed` reservations, unless it's asked to
   cancel them with it (ADR-0038), nor over another block of the same resource. Creating a block takes the same per-resource lock as booking,
   so a block and a reservation can never both claim one slot (ADR-0015).
8. **Accounts (ADR-0020).** Each account has one role. Only an `Employee` has a manager, and
   that manager is an active `Manager`. A Manager manages only their own team; an Admin
   manages everyone. Nobody changes their own role or disables themselves. There is always
   at least one active Admin. A Manager who still has team members can't be given another
   role. Only a sign-up waiting for approval is ever deleted (by rejecting it); any other
   account is disabled instead, which keeps its reservations and history.
9. **Team resources (ADR-0022).** A resource with teams may be seen, booked and blocked only by
   those teams' members and managers, and by Admins; for anyone else it doesn't exist (404).
   A resource with no teams is shared by everyone. A Manager manages only resources that
   belong to their team alone. A Manager whose team has resources keeps the role until they're
   shared or given to another team.
10. **Check-in (ADR-0030).** A booking of a resource with `CheckInRequired` is checked in by its
    owner at the door, from 10 minutes before its start until 15 minutes after (never once it's
    over; the 15 minutes are `CheckIn:GraceMinutes`, ADR-0040), with the resource's current
    `CheckInCode`. One nobody checked in to by then is
    released: `Cancelled`, with `ReleasedAt`.
    - This applies only when the booking's own `CheckInRequired` and its resource's are both
      set, so switching check-in on doesn't catch bookings made without knowing, and switching
      it off frees them all.
    - A check-in and a release are decided under the reservation's lock, and their time
      conditions are exact opposites, so a booking is never both checked in and released.
    - The single definition lives in `SmartDesk.Domain.Rules.CheckInRules`.
    - Anyone invited to the booking may check it in too (ADR-0032).
    - While a door screen is set up, only its code checks in: this 30-second step's or the
      last one's (ADR-0034). Five minutes before a release, the owner and those invited are
      warned.
11. **Meetings (ADR-0032).** A Manager invites their own team's active members, an Admin any
    active account, an Employee nobody. Each person added must be able to use the resource, and
    the resource's `Capacity` must hold everyone, the organizer included. A new start or another
    resource puts every answer back to Pending. A reason for not coming is only ever in the
    organizer's message.
12. **Series (ADR-0035).** Every date of a series follows the rules of any booking, and they're
    booked together, in one transaction under the resource's lock: one date that isn't free
    stops them all unless the booker chose to skip such dates. The dates keep the first one's
    local time in the booker's time zone; the last starts at most 180 days ahead; a weekly
    series includes the day it starts on; no date runs into the next.
13. **Problem reports (ADR-0037).** Anyone who may use a resource may report a problem with it.
    While a report of a category is unresolved on a resource, another of the same category is
    refused (`Other` excepted); reporting takes the resource's lock, so two at once can't both
    get in. Only those who may manage the resource move a report on, and `Resolved` is final.
    Resolving tells the reporter in their inbox, unless they resolved it themselves. The single
    definition of "the same problem" lives in `SmartDesk.Domain.Rules.IssueRules`.
14. **Visitors (ADR-0069).** A host registers their own visitors, 50 at most still to come. The
    visitor's link may say they've arrived only from two hours before `ExpectedAt` until twelve
    hours after; their host or an Admin may say so at any time. The first arrival is written
    only where there was none, in the transaction that tells the host, so they're told once
    however it was said - and not at all when they said it themselves. A visit arrived can't be
    called off, and one not arrived can't be left. The single definition lives in
    `SmartDesk.Domain.Rules.VisitRules` and `VisitSteps`.
15. **Closed days (ADR-0071).** Nothing of any kind is booked, moved, extended or offered from
    the waiting list into a time the office is shut, and no visitor is expected then; the booking
    policy keeps to it after the resource's lock. Closing a day, which takes every resource's
    lock, ends the bookings it runs into only when the Admin says so: those that start before it
    shuts are cut short, the others cancelled, and their people told why. A day is closed from
    the office's today to `ClosedDayRules.MaxDaysAhead` (732) days on.

## Concurrency (formerly an open question)

Settled in `docs/DECISIONS.md`, ADR-0011: an exclusion constraint *and* a per-resource lock -
see rule 5 above and the Constraints section.
