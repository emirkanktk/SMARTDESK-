# SmartDesk

Office resource & reservation management system - employees book shared resources
(meeting rooms, desks, company cars, equipment) for a time range; the backend rejects
overlapping bookings, and reservation changes reflect live on every open screen via
SignalR.

Docs: [Architecture](docs/ARCHITECTURE.md) · [Data model](docs/DATA_MODEL.md) ·
[API contracts](docs/API_CONTRACTS.md) · [Decisions](docs/DECISIONS.md) ·
[Team sync](docs/TEAM_SYNC.md) · [Demo runbook](docs/DEMO.md) · [UI demo](docs/DEMO_UI.md)

## What it does

- **Front page, sign-in and sign-up** - visitors land on a public page that explains
  SmartDesk and leads to sign-in (email and password, JWT) or sign-up. Signed-in users go
  straight to their dashboard. Three roles: `Employee`, `Manager` (runs a team) and `Admin`.
- **Accounts and teams** - a Manager signs up and an Admin approves them. An Employee signs up
  with their manager's email, and that manager approves them into the team. Managers and
  Admins can also add people with a temporary password, which is changed at the first sign-in.
  Admins change roles, move people between teams and disable accounts
  ([ADR-0020](docs/DECISIONS.md), [ADR-0021](docs/DECISIONS.md)).
- **Face ID instead of a password** - a passkey, added on the profile with the password, signs
  in with Face ID, a fingerprint or Windows Hello in one tap, no email or password. The device
  keeps the key; the server keeps only what checks it, and only SmartDesk's own address can use
  it, so it can't be phished ([ADR-0057](docs/DECISIONS.md)).
- **Signed-in devices** - the profile lists every device the account is signed in on, "Safari ·
  iPhone" with when it was last used, and signs any of them out from there, or all the others at
  once. The app open on that device goes to the sign-in page by itself, within seconds
  ([ADR-0061](docs/DECISIONS.md)).
- **New sign-in notices** - a sign-in on a device the account hasn't been used on before is
  emailed to its owner, and sent to their phones and browsers with notifications on: which
  device, when, how, and a link to sign it out. The browser is known by a cookie of its own,
  not by where it is ([ADR-0062](docs/DECISIONS.md)).
- **Your data** - **Download my data** on the profile saves everything SmartDesk keeps about you
  as one file: the account, sign-ins, bookings and invitations, messages, choices, visitors and
  the history of what you did - but no password, key or secret link. KVKK's right of access,
  without asking anyone ([ADR-0073](docs/DECISIONS.md)).
- **Erasing a former employee** - once an account is disabled, an Admin can erase its personal
  data for good: the name, email, password, devices and everything that was only theirs go,
  bookings still to come are cancelled with the people invited told, and what happened stays
  under "Former user" - the history too, with the name and notes masked. KVKK's right to
  erasure ([ADR-0074](docs/DECISIONS.md)).
- **Resources** - meeting rooms, desks, company cars, projectors, cameras - with type,
  capacity, location, features, a status (`Active` / `Inactive` / `Maintenance`) and a photo,
  or their type's picture until someone uploads one ([ADR-0027](docs/DECISIONS.md)).
  A resource belongs to one or more teams, whose members can see and book it, or it is shared
  by everyone ([ADR-0022](docs/DECISIONS.md)). Admins manage every resource; a Manager adds
  and edits the ones that belong to their team alone. Everyone can browse and filter what
  they can use.
- **Availability search** - which resources are free for a time range, by type and capacity.
- **Blocked windows** - Admins can take a resource out of booking for a specific window
  (maintenance, an event) with a reason that booking attempts then show. The bookings already
  in it are listed first, each moving to a free place like it or cancelled, as the admin
  chooses, and everyone on them is told where and why ([ADR-0070](docs/DECISIONS.md)).
- **Reservations** - book, change, and cancel, up to 180 days ahead. The backend refuses
  overlapping bookings, bookings in the past, and bookings of resources that aren't active,
  and it holds under concurrent requests. The owner or an Admin can change or cancel. A
  resource with bookings still to come can't be put into maintenance or switched off until
  they're cancelled or moved ([ADR-0024](docs/DECISIONS.md)). A time that's taken comes back
  with the nearest free times on the same resource and the others of its kind free then, each
  a click away ([ADR-0042](docs/DECISIONS.md)).
- **Booking rules** - an Admin sets, for each kind of resource, how long a booking may last,
  how many days ahead it may start, how many one person may have at once, and whether it keeps
  to office hours, and sets when the office is open. Every way of booking keeps to them, the
  booking form says them before it asks, and the search and suggestions only offer what they
  allow ([ADR-0046](docs/DECISIONS.md)).
- **Closed days** - an Admin closes the office for a day, all day or from a time on an eve, or
  for a year's public holidays in Turkey at once. Nothing of any kind can be booked then; the
  bookings it runs into are shown first, then cancelled or cut short, and everyone on them is
  told why. The calendar, Who's in and the weekly chart say which days
  ([ADR-0071](docs/DECISIONS.md)).
- **Approval** - a kind of resource, a company car say, can wait for an Admin's approval: a
  booking of it is asked for and holds its time, Admins approve or decline it, saying why, on
  **Approvals**, and whoever asked hears in their inbox. A request nobody answers lapses at its
  start ([ADR-0049](docs/DECISIONS.md)).
- **Waiting list** - or wait for that time instead: when it frees up - cancelled, released for
  want of a check-in, ended early or moved - it's booked for whoever joined the line first,
  and their inbox says so. My reservations shows what you wait for and your place in line
  ([ADR-0043](docs/DECISIONS.md)).
- **Calendar and dashboard** - reservations in a date range (who booked what), and a daily
  overview: today's reservations, what's in use right now, and your upcoming bookings, with
  "today" computed in the user's time zone. Its **Weekly occupancy** shows how many people are
  in each day of this week or the next, your team in teal and your own days dotted; a day opens
  Who's in at it ([ADR-0067](docs/DECISIONS.md)).
- **Favourite resources** - a star on **Resources** keeps what you book often with your
  account, the same on every device: the dashboard lists your favourites with whether each is
  free and a **Book** button, and the booking form has them first
  ([ADR-0051](docs/DECISIONS.md)).
- **Your usual desk** - once you've booked a desk twice, the dashboard shows the one you book
  most with the next five days the office is open, at the time you usually book it for: one tap
  books a day, with the reminder you had last time. A day you've a desk already says so; on one
  it's taken, closed or out of use, the best free desk then is the one to tap - a favourite
  first, then one on the same floor ([ADR-0075](docs/DECISIONS.md)).
- **In your own calendar** - "Add to calendar" on a booking or an invitation gives an `.ics`
  file that Outlook, Google Calendar or a phone's calendar adds. Or make a personal calendar link
  on your profile and subscribe to it once: the calendar then shows your bookings and the
  meetings you're invited to, and keeps up with them by itself. A new link cuts off the old one
  ([ADR-0048](docs/DECISIONS.md)).
- **Floor plan** - each floor's plan, a picture an Admin uploads, with the floor's resources on
  it: green when free, red in use, grey out of use, now or at a chosen time, and changing live.
  Choosing one opens the booking form from when it's free. Admins place resources by dragging
  them or with the arrow keys; a manager places their team's own
  ([ADR-0041](docs/DECISIONS.md)). An Admin switches it to **Usage**: each place coloured by how
  much of the office's hours it was booked over the last 7, 30 or 90 days, so the desks that
  stand empty show at a glance ([ADR-0059](docs/DECISIONS.md)). A place in use shows who's
  there in initials, yours in indigo and your team's in teal, and **Who's here**, under the
  plan, lists everyone on the floor and points out where each one is
  ([ADR-0066](docs/DECISIONS.md)).
- **Who's in** - everyone in the office on a day, today or any other: what each person booked
  and the meetings they said they'd come to, with where and when. **My team** narrows it to your
  team, to pick a day you're in together, a name finds someone, and a place opens the floor
  plan at it ([ADR-0063](docs/DECISIONS.md)).
- **Reminders** - the owner can ask to be reminded 5, 15, 30 or 60 minutes before a reservation
  starts. The reminder arrives in the app, and as a desktop notification when allowed
  ([ADR-0018](docs/DECISIONS.md)).
- **Check-in with a QR code** - a room can ask for its bookings to be checked in: whoever
  booked it scans the QR code at the door from 10 minutes before the start until 15 minutes
  after (a setting). A booking nobody checks in to is released, so the room goes back to
  people who are there. The resource form shows the code and a sheet to print; switched off,
  nothing changes ([ADR-0030](docs/DECISIONS.md)). To try it on one machine, switch it on for
  a room, book the room for a few minutes from now, and open the link under its QR code.
- **A door screen** - a tablet at the door shows the room's day and a QR code that changes every
  30 seconds, so only someone standing there can check in. At the door you can also book a free
  room on the spot, make a booking run longer or end it, and five minutes before a release
  everyone on the booking is warned ([ADR-0034](docs/DECISIONS.md)).
- **A lobby screen** - a TV in the lobby shows, from across the room, which meeting rooms are free
  now and until when, the meetings still to come today, the free desks on each floor and how many
  people are in, with a QR code that opens SmartDesk on a phone. Nobody signs in on it and it
  shows no names: an Admin sets it up, for the whole office or one floor, from a link shown once,
  and takes it down from there ([ADR-0064](docs/DECISIONS.md)).
- **Announcements** - an Admin tells the whole office something: breakfast on Friday, a lift out
  of order. It shows at the top of everyone's dashboard as a card in its own colour - news, good
  news or a heads-up - and runs along the top of the lobby screens, until its last day. It can go
  to the phones with notifications on too, and each person can hide it for themselves. The Admin
  sees it as it will show while writing it ([ADR-0065](docs/DECISIONS.md)).
- **Visitors** - someone coming to see you? Register them with when they're due and send them
  their invitation: shared from the phone, copied, or scanned off the screen. They open it on
  their phone with no account and tap **I'm here** at the door, and you're told at once, in the
  inbox and on your phones. Asked to, the lobby screens welcome them by first name for ten
  minutes. Admins see the day's visitors for the whole office at reception and can let them in;
  visits go a month after their day, the visitor's name with them
  ([ADR-0069](docs/DECISIONS.md)).
- **Reporting a problem at the door** - the QR code at a resource's door also opens a way to
  report a problem with it: what it's about, a few words, a photo from the phone's camera, and
  whether it can't be used meanwhile. The page lists the problems already reported and not fixed
  yet, and the same problem isn't reported twice. Every resource has a QR code now, check-in or
  not, and **QR labels** prints many at once, eight to an A4 sheet with lines to cut along
  ([ADR-0037](docs/DECISIONS.md)).
- **No account needed at the door** - a phone nobody is signed in on opens the page a QR code
  leads to as it is: the room and what it's doing now, a check-in for the booking waiting for
  it, whoever's it is, and a way to report a problem. Booking on the spot still takes an
  account, and signing in comes back to the same page ([ADR-0050](docs/DECISIONS.md)).
- **Reported problems** - Admins, and managers for their team's own resources, see reports come
  in live, with a toast and a count in the menu. They take them up and resolve them, and the
  reporter is told in their inbox. A broken resource can be taken out of use until a chosen time:
  the screen first shows where each booking in that time goes - a free place like it, the
  nearest first, or cancelled when there's none - and their people are told where and why
  ([ADR-0038](docs/DECISIONS.md), [ADR-0070](docs/DECISIONS.md)).
- **Bookings that repeat** - every day, every weekday, every week or every 2 weeks until a last
  day: the form lists the dates first, those that aren't free with why, and books them all at
  once or only the free ones. Each date is a booking of its own; the rest of a series can be
  cancelled from any date, and those invited answer once for every date
  ([ADR-0035](docs/DECISIONS.md)).
- **Running over** - ten minutes before a booking ends, its owner is asked whether they need
  longer, and extends it by 15, 30 or 60 minutes with a click, only as far as the room is free;
  everyone invited is told ([ADR-0033](docs/DECISIONS.md)). A booking in progress also has
  **Extend** in My reservations.
- **Meetings and an inbox** - a manager books a room and ticks whom of the team to meet; an
  admin may invite anyone. Each person gets a message in their SmartDesk inbox, and another if
  the meeting moves or is cancelled, and answers there: coming, or not and why. The organizer
  sees every answer, and the reason only they read ([ADR-0032](docs/DECISIONS.md)).
- **Usage report** - for Admins: how much each resource, type and person booked over up to
  92 days, and how full the office day was (the office's hours, Monday to Friday 09:00-18:00
  until an Admin changes them, in the admin's time zone - [ADR-0017](docs/DECISIONS.md)). It shows when the office is busiest, as a heat
  map of weekdays and hours, and how often bookings go unused: the share cancelled, and the
  share of check-ins nobody came to ([ADR-0044](docs/DECISIONS.md)). It downloads as an Excel
  workbook, in the app's language ([ADR-0045](docs/DECISIONS.md)).
- **History** - for Admins, every change to bookings, resources, the booking rules, problems
  and accounts, kept as it's saved: what, who - or that it was someone at the door without an
  account, or SmartDesk itself - when, and each field before and after, in words. Filters narrow
  it to an area, a person or some days, and a resource's edit page opens its own history.
  Passwords and QR codes only show that they changed ([ADR-0052](docs/DECISIONS.md)).
- **Live updates** - after a reservation is created, changed, or cancelled, every connected
  screen receives `ReservationCreated`, `ReservationUpdated`, or `ReservationCancelled`
  ([ADR-0014](docs/DECISIONS.md)).
- **Turkish and English** - the whole app, in Turkish unless the user picks English. The
  API's messages follow the language on screen, and emails go out in the recipient's
  language ([ADR-0023](docs/DECISIONS.md), [ADR-0025](docs/DECISIONS.md)).
- **An app on the home screen** - a phone installs it from the browser, and a computer from
  Chrome or Edge. It opens like an app, and without a network it still opens, saying so. A new
  release arrives in the background and asks for a reload; door screens take it by themselves
  ([ADR-0054](docs/DECISIONS.md)). On a phone the main screens are in a bar at the bottom,
  where a thumb reaches, and the rest a tap away in its menu
  ([ADR-0055](docs/DECISIONS.md)).
- **Notifications on the phone** - the reminder before a booking, the warning before it's
  released, invitations, approvals and everything else that reaches the inbox, on the lock
  screen of a phone or a computer even with the app closed - on an iPhone, from the app on its
  home screen. Encrypted for each device and sent through its own push service by the API itself;
  off until the server has its keys ([ADR-0056](docs/DECISIONS.md)). The app's icon shows how
  many messages are unread, as an app's does ([ADR-0058](docs/DECISIONS.md)). Each working
  morning at 08:30, one notification with the day: "09:00–17:00 Desk 5-02 · Your team in the
  office: 4 · Visitors you're expecting: 1". Each person chooses on their profile which kinds
  they get, and quiet hours when none comes ([ADR-0072](docs/DECISIONS.md)).
- **Booking assistant (optional)** - with an Anthropic API key, a conversation in the corner of
  every screen: "a room for 4 tomorrow at 10". It looks things up as the user and offers
  bookings and cancellations as cards. Nothing is booked until the user presses a card's button
  ([ADR-0029](docs/DECISIONS.md)).

| Layer | Stack |
|---|---|
| Frontend | Angular 22 (standalone components, Signals, Reactive Forms) |
| Backend | .NET 10 Web API, Onion Architecture, CQRS with MediatR, FluentValidation |
| Data | PostgreSQL via EF Core; ASP.NET Core Identity for users, roles and passkeys (WebAuthn) |
| Real-time | SignalR |
| Notifications (optional) | Web Push, encrypted (RFC 8291) and signed (RFC 8292) by the API with .NET's own cryptography |
| Assistant (optional) | Claude, through Anthropic's official .NET SDK, or Gemini over its REST API (ADR-0036) |

### Design highlights

- **Overlaps are impossible, not just unlikely.** Bookings of one resource are serialized by
  a row lock, and a PostgreSQL exclusion constraint rejects an overlapping row however it
  arrives. Tested with 30 simultaneous requests for the same slot: exactly one succeeds, the
  rest get a clean 409 ([ADR-0011](docs/DECISIONS.md), [ADR-0013](docs/DECISIONS.md)).
- **One overlap rule everywhere.** Search, booking, updates and the calendar all use the
  same half-open `[start, end)` definition from the Domain layer, so back-to-back bookings
  work and "shown as free" and "can be booked" can't disagree.
- **Times are UTC on the wire, "today" is local.** The dashboard takes the browser's IANA
  time zone, so the day boundary is right in Istanbul and on daylight-saving days
  ([ADR-0012](docs/DECISIONS.md)).
- **Secure by default.** Every endpoint requires a signed-in user unless explicitly marked
  anonymous; account lockout plus a per-client login rate limit ([ADR-0008](docs/DECISIONS.md)).
- **The page runs only its own scripts.** Its Content Security Policy allows the app's scripts
  and, by its hash, the one inline script: a script slipped into a page doesn't run. The server
  adds what a page can't say for itself: no other site may show the app in a frame
  (clickjacking), and each file is what its type says ([ADR-0060](docs/DECISIONS.md)).
- **Every error is RFC 7807 ProblemDetails**, and the 409 messages are written to be shown to
  users as-is.
- **Logs you can query.** Every request is a line with its status, time and user, and every
  value in a message a field of its own, searchable in Seq; tokens in query strings never reach
  it ([ADR-0053](docs/DECISIONS.md)).

## Prerequisites

- .NET 10 SDK
- `dotnet tool install --global dotnet-ef` (EF Core CLI - not bundled with the SDK)
- Node.js 22.22+ or 24.15+ (what Angular 22 supports; CI uses 24) and Angular CLI 22
  (`npm i -g @angular/cli`)
- Docker Desktop (for local PostgreSQL, or to run the whole app in containers)
- Trust the local HTTPS dev certificate once per machine: `dotnet dev-certs https --trust`
  (skip this and the Angular dev server's calls to the API will fail with a cert error, not
  a CORS one - the symptoms look similar in the browser console, don't confuse them)

## Backend setup

```bash
# 1. Start PostgreSQL, Mailpit (catches the emails the API sends) and Seq (its log)
docker compose up -d

# 2. Set the JWT signing key (local dev only - never commit this; at least 32 characters)
dotnet user-secrets set "Jwt:Key" "<a long random string>" --project src/SmartDesk.API

# 3. Apply migrations
dotnet ef database update --project src/SmartDesk.Infrastructure --startup-project src/SmartDesk.API

# 4. Run the API
dotnet run --project src/SmartDesk.API --launch-profile https
```

The `https` launch profile in `src/SmartDesk.API/Properties/launchSettings.json` serves
`https://localhost:7065` (and `http://localhost:5291`). `7065` is what
`frontend/src/environments/environment.development.ts` calls, so update both together if you
change it. A bare `dotnet run` picks the first profile, `http`, which listens on
`http://localhost:5291` only: enough for Swagger (as in `docs/DEMO.md`), but the dev frontend
can't reach it. In development, Swagger UI is served at `/swagger`
(raw OpenAPI document at `/openapi/v1.json`): call `POST /api/auth/login`, copy the
`accessToken`, and paste it into **Authorize** to try the protected endpoints. Allowed
frontend origins for CORS are `Cors:AllowedOrigins` in `appsettings.Development.json` (see
`docs/DECISIONS.md`, ADR-0006).

**Email.** The API sends email for password resets (ADR-0019) and for sign-ups, approvals and
new accounts (ADR-0020). In Development it goes to
**Mailpit**, started by `docker compose up -d`: open `http://localhost:8025` to read it. Links
in emails point at `App:FrontendUrl` (`http://localhost:4200` in Development; required
elsewhere). For a real mail server, set `Email:Smtp:Host`, `Port` and `From`, plus
`Username` / `Password` as environment variables or secrets. Outside Development the API
refuses to start without `Email:Smtp:Host`. In Development, leaving it out writes each email,
link included, to the API log instead.

**Logs (ADR-0053).** The API logs with Serilog: to the console, and in Development to **Seq**,
started by `docker compose up -d`: open `http://localhost:5341` to search it. Every request is
a line - method, path, status, time, and `UserId` when someone is signed in - and every value
in a message is a field of its own, so `StatusCode >= 500` or `UserId = '…'` finds what you're
after. Without Seq the console has it all. Elsewhere, set `Seq:ServerUrl` (and `Seq:ApiKey`)
for a Seq of your own, or leave it out. How much is written comes from the `Serilog` section
of `appsettings.json`: `Serilog__MinimumLevel__Default=Debug` as an environment variable, say.
Query strings, which can carry tokens, are never written.

**Check-in.** A booking of a resource that asks for a check-in is released when nobody has
checked in `CheckIn:GraceMinutes` after its start: 15 by default, from 1 to 60 (ADR-0040).
For a demo, `CheckIn__GraceMinutes=1` shows a release within a minute or so; the app reads the
setting from the API, so its texts and times follow.

**The morning summary (ADR-0072)** goes out at `MorningSummary:At` on the office's clock:
`08:30` by default, from `05:00` to `12:00`; a server that was down then sends it up to three
hours late, and never twice a day. `MorningSummary__Enabled=false` turns it off.

**Passkeys (ADR-0057).** Signing in with Face ID, a fingerprint or Windows Hello needs no setup,
only a page opened over https or on `localhost`. A passkey belongs to the domain of the page it
was made on, so the API takes passkeys only from the addresses the app is served at:
`App:FrontendUrl` and `Cors:AllowedOrigins` (both `http://localhost:4200` in Development).
Opening the app at another address - a tunnel to a phone, say - means setting `App__FrontendUrl`
to it, and a passkey made there works only there.

### Demo users (Development only)

Seeded automatically on startup in the Development environment (see `docs/DECISIONS.md`,
ADR-0007). All four share the password `SmartDesk123!`.

| Email | Role |
|---|---|
| `admin@smartdesk.local` | Admin - manages every account, resource and block |
| `manager@smartdesk.local` | Manager - manages their own team (both employees below) and its resources (Meeting Room B, Projector P-1) |
| `employee1@smartdesk.local` | Employee, in the manager's team |
| `employee2@smartdesk.local` | Employee, in the manager's team |

**Accounts (ADR-0020, ADR-0021).** Anyone can sign up as a **Manager**, whom an Admin
approves, or as an **Employee** by giving their manager's email, and that manager approves
them into the team. Both sides are emailed. A Manager can also add team members directly with
a temporary password, which the member must change at their first sign-in. Admins can add
accounts of any role the same way, change roles, move employees between teams, disable or
re-enable accounts, set temporary passwords, and erase a disabled former employee's personal
data (ADR-0074). An account that is disabled, or whose role or password changes, is signed out
everywhere on its next request. The endpoints
are in [API contracts](docs/API_CONTRACTS.md) under Users and Team.

**Outside Development** there are no demo users. Give the first admin through configuration,
as environment variables or a secret, never in appsettings (ADR-0016):

```bash
export BootstrapAdmin__Email="it-admin@company.example"
export BootstrapAdmin__Password="<a strong password>"
```

On startup the API creates that account if it doesn't exist and makes sure it is an Admin.
An existing account keeps its password, so the variables can stay or be removed once the admin
has signed in. Setting only one of the two stops startup with an error. With neither set and
no admin in the database, the API logs a warning.

Five wrong passwords in a row lock an account for five minutes, and one client can try at
most 60 logins a minute in Development (10 elsewhere; `RateLimiting:LoginPermitsPerMinute`).

`GET /health` answers `Healthy` once the API can reach PostgreSQL and every migration has
been applied - a quick check that the backend is up and usable. `GET /health/live` answers
as long as the process runs, whatever the database says.

**A lived-in office for a demo (ADR-0047).** On a fresh Development database - migrated, with
no bookings yet - run the API once with `--demo-data`:

```bash
dotnet run --project src/SmartDesk.API -- --demo-data
```

It adds two more managers and fifteen people in three teams (Turkish names from Bogus, emails
like `onur.beserler@smartdesk.local`, the same password), rooms and desks on three floors with
their plans, six weeks of bookings behind and two ahead - checked in, released, cancelled,
meetings with people invited, two weekly series - a few problem reports, a blocked window and
a waiting list. Then it stops; start the API as usual. The usage report, the floor plan and the
calendars have something to show from the first minute. It's the same office on every run,
relative to the day, and it leaves Meeting Room A and the Board Room free from now on, for
the walkthrough in [docs/DEMO_UI.md](docs/DEMO_UI.md). On a database with bookings it does
nothing, and outside Development it refuses.

Migrations are applied on purpose (step 3 above). Setting `Database:MigrateOnStartup` to
`true` (environment variable `Database__MigrateOnStartup=true`) makes the API apply pending
migrations itself before seeding - meant for a throwaway database such as a container's,
not for a shared one.

### Optional: run the API in Docker

`docker compose up -d` starts PostgreSQL, Mailpit and Seq only. To run the API next to them,
set a signing key of at least 32 characters and start the `api` profile. Do not also
`dotnet run` against the same database if you only wanted one of them; they can share
PostgreSQL, but the container listens on port 8080, not the launchSettings ports.

```bash
export JWT_KEY="<a long random string>"
docker compose --profile api up -d --build
curl http://localhost:8080/health
```

The container uses `ASPNETCORE_ENVIRONMENT=Development` and
`Database__MigrateOnStartup`, so a fresh database is migrated and the demo users and
sample resources are seeded. This is a local stand-in, not a production image. Point the
Angular dev server at `http://localhost:8080/api` if you use this profile instead of
`dotnet run`.

The Development seed also creates eight sample resources (meeting rooms, desks, a company
car, a projector, and a camera under maintenance) when the database has none. The five
resource types come from a migration and exist in every environment (ADR-0010).

### Optional: the whole app in Docker

The `app` profile runs everything in containers: PostgreSQL, Mailpit, Seq, the API, and the
app's production build behind nginx (ADR-0031). The API's log is in Seq at
`http://localhost:5341`. No .NET SDK or Node.js needed, only Docker:

```bash
export JWT_KEY="<a long random string>"
docker compose --profile app up -d --build
```

Then open `http://localhost:4200` and sign in as one of the demo users above (a production
build doesn't list them on the front page). That's the address `ng serve` uses, so stop
`ng serve` first. The API's Development settings name it too, so links in emails work.

- nginx serves the app and passes `/api` and `/hubs` (SignalR's WebSocket) to the API, so
  the browser sees one origin, as with `ng serve`. The session cookie needs that (ADR-0026).
- The API believes nginx's `X-Forwarded-For` (ADR-0028), so each user has their own sign-in
  limit. For that, nginx has a fixed address on a network of its own, `172.28.42.0/24` in
  `docker-compose.yml`. If that subnet is taken on your machine, change it and the two
  addresses that go with it.
- nginx's access log leaves out query strings, which carry SignalR's token and a password
  reset link's.
- nginx sends security headers with each of the app's files (`frontend/security-headers.conf`,
  ADR-0060): no framing by other sites, `nosniff`, `Referrer-Policy: same-origin` and a few
  more. The API's answers keep their own.
- Like the `api` profile, this is a local stand-in in Development with the demo data, not a
  production setup: there's no HTTPS, and the API's port 8080 is open too.

`docker compose --profile app down` stops it; add `-v` to drop the database as well.

### Optional: the booking assistant

The assistant is off until the API has a key for its model (ADR-0029). Without one the app
shows no assistant, and everything else works as usual. To turn it on locally with Claude:

```bash
dotnet user-secrets set "Assistant:ApiKey" "<your Anthropic API key>" --project src/SmartDesk.API
```

Or with Google's Gemini (ADR-0036), with a key from Google AI Studio:

```bash
dotnet user-secrets set "Assistant:Provider" "Gemini" --project src/SmartDesk.API
dotnet user-secrets set "Assistant:ApiKey" "<your Gemini API key>" --project src/SmartDesk.API
```

Restart the API after changing either. The model is `Assistant:Model` for Claude and
`Assistant:GeminiModel` for Gemini (`gemini-flash-latest`, Google's newest Flash).

Elsewhere, set the environment variable `Assistant__ApiKey`; never put the key in
`appsettings`. The other settings are in `appsettings.json` under `Assistant`: `Model`
(`claude-opus-5-5`), `Effort` (`low`), `MaxTokens`, `MaxToolRounds` and `TimeoutSeconds` (`90`,
the most one answer may take before the user is asked to try again). Each question is a
paid call to the model. A user can ask 20 a minute (`RateLimiting:AssistantPermitsPerMinute`),
and the API log shows the tokens each answer used.

### Optional: notifications on phones and browsers

Notifications are off until the API has a VAPID key pair (ADR-0056). Make one:

```bash
dotnet run --project src/SmartDesk.API -- --vapid-keys
```

It prints the three `dotnet user-secrets set` lines to run: `WebPush:PublicKey`,
`WebPush:PrivateKey`, and `WebPush:Subject`, where a push service can reach whoever runs the
server - a `mailto:` address or an `https:` page, not on `localhost` or `.local`, which Apple
refuses. Restart the API. Elsewhere, set `WebPush__PublicKey`, `WebPush__PrivateKey` and
`WebPush__Subject` in the environment; never put the private key in `appsettings`. Keep the pair:
the devices that turned notifications on with one get nothing sent with another until they turn
them on again.

A device turns them on from **Profile**, under **Notifications**, in a production build, which has
the service worker (ADR-0054; see the frontend README); an iPhone, from the app added to its Home
Screen. **Send a test** reaches every device the account has them on.

### Optional: on a free cloud

One container on Render's free plan, the database on Neon's, at an address of its own that
works from anywhere ([docs/DEPLOY.md](docs/DEPLOY.md), ADR-0068). `deploy/Dockerfile` builds
the app and the API into one image, the API serving the app itself; `render.yaml` gives Render
the rest, and asks only for the database and your Admin account.

[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](https://render.com/deploy?repo=https://github.com/emirkanktk/SMARTDESK-)

### Behind a reverse proxy

In production the API sits behind a reverse proxy that terminates HTTPS (nginx, a load
balancer). The API reads the client's address and the original scheme from the proxy's
`X-Forwarded-For` and `X-Forwarded-Proto` headers, but only when the request comes from a
proxy it trusts (ADR-0028). A proxy on the same machine is trusted as it is. Any other proxy
has to be listed, or every user shares one sign-in rate limit and HSTS is never sent:

```bash
ForwardedHeaders__KnownProxies__0=10.0.0.5         # the proxy's address, or
ForwardedHeaders__KnownNetworks__0=172.18.0.0/16   # the network it's on, e.g. a Docker network
```

### API at a glance

Full shapes, rules and error codes: [`docs/API_CONTRACTS.md`](docs/API_CONTRACTS.md).

| Area | Endpoints |
|---|---|
| Auth | `POST /api/auth/login`, `GET /api/auth/me` |
| Passkeys | `GET /api/auth/passkeys`, `POST /api/auth/passkeys/creation-options`, `POST /api/auth/passkeys`, `DELETE /api/auth/passkeys/{id}`; `POST /api/auth/passkeys/request-options` and `POST /api/auth/passkeys/sign-in` (no user) (ADR-0057) |
| Signed-in devices | `GET /api/auth/sessions`, `DELETE /api/auth/sessions/{id}`, `POST /api/auth/sessions/end-others` (ADR-0061) |
| Your data | `GET /api/auth/me/data`, a file (ADR-0073) |
| Resources | `GET /api/resource-types`, `GET /api/resources`, `GET /api/resources/{id}`, `GET /api/resources/available`, `POST /api/resources` (Admin), `PUT /api/resources/{id}` (Admin), `PATCH /api/resources/{id}/status` (Admin) |
| Favourites | `GET /api/favorites`, `PUT /api/favorites/{resourceId}`, `DELETE /api/favorites/{resourceId}` (ADR-0051) |
| Resource blocks | `GET /api/resource-blocks?from=&to=`, `GET /api/resource-blocks/plan?resourceId=&startDateTime=&endDateTime=` (Admin, ADR-0070), `POST /api/resource-blocks` (Admin), `DELETE /api/resource-blocks/{id}` (Admin) |
| Reservations | `POST /api/reservations`, `GET /api/reservations?from=&to=` (calendar), `GET /api/reservations/mine`, `GET /api/reservations/{id}`, `PUT /api/reservations/{id}`, `POST /api/reservations/{id}/cancel` |
| Series | `GET /api/reservations/series/preview`, `POST /api/reservations/series`, `POST /api/reservations/{id}/cancel-following` (ADR-0035) |
| Running over | `GET /api/reservations/{id}/extension`, `POST /api/reservations/{id}/extend` (ADR-0033) |
| Calendar | `GET /api/reservations/{id}/calendar` (an `.ics` file), `GET`/`POST`/`DELETE /api/calendar/subscription`, `GET /api/calendar/feed.ics?token=` (the link's token, no user) (ADR-0048) |
| Notifications | `GET /api/push`, `PUT`/`DELETE /api/push/subscription`, `POST /api/push/test` (ADR-0056); `GET`/`PUT /api/notification-preferences` (ADR-0072) |
| Approvals | `GET /api/approvals`, `POST /api/approvals/{id}/approve`, `POST /api/approvals/{id}/decline` (Admin) (ADR-0049) |
| Booking rules | `GET /api/booking-rules`, `PUT /api/booking-rules/office-hours` (Admin), `PUT /api/booking-rules/types/{id}` (Admin) (ADR-0046) |
| Closed days | `GET /api/closed-days?from=&to=`, `GET /api/closed-days/plan?date=&closesAt=`, `POST /api/closed-days`, `DELETE /api/closed-days/{id}`, `GET /api/closed-days/holidays/{year}`, `POST /api/closed-days/holidays` (all but the first Admin) (ADR-0071) |
| Door screen | `POST`/`DELETE /api/resources/{id}/door-screen`, `GET /api/door/{id}` (the screen's token, no user), `POST /api/reservations/{id}/end` (ADR-0034) |
| Door page | `GET /api/door/{id}/visit`, `POST /api/door/{id}/check-in`, `POST /api/door/{id}/issues` (the QR code's code, no user) (ADR-0050) |
| Lobby screens | `GET`/`POST /api/lobby-screens`, `DELETE /api/lobby-screens/{id}` (Admin); `GET /api/lobby` (the screen's token, no user) (ADR-0064) |
| Announcements | `GET /api/announcements`; `GET /api/announcements/all`, `POST /api/announcements`, `DELETE /api/announcements/{id}` (Admin) (ADR-0065) |
| Visitors | `GET /api/visits/mine`, `POST /api/visits`, `POST /api/visits/{id}/link`, `POST /api/visits/{id}/arrived`, `POST /api/visits/{id}/left`, `DELETE /api/visits/{id}`; `GET /api/visits?date=&timeZone=` (Admin); `GET /api/visits/{id}/invitation`, `POST /api/visits/{id}/invitation/arrived`, `POST /api/visits/{id}/invitation/left` (the link's token, no user) (ADR-0069) |
| Meetings | `GET /api/reservations/invitees`, `GET /api/reservations/invited`, `POST /api/reservations/{id}/response` (ADR-0032) |
| Inbox | `GET /api/inbox`, `GET /api/inbox/unread-count`, `POST /api/inbox/{id}/read`, `POST /api/inbox/read-all` |
| Dashboard | `GET /api/dashboard?timeZone=Europe/Istanbul`; `GET /api/dashboard/usual-desk`, the usual desk (ADR-0075) |
| Who's in | `GET /api/whos-in?date=&timeZone=` (ADR-0063); `GET /api/whos-in/teammates`, for the floor plan (ADR-0066); `GET /api/whos-in/week?date=&timeZone=`, the dashboard's week (ADR-0067) |
| Reports | `GET /api/reports/usage?from=&to=&timeZone=` (Admin) |
| History | `GET /api/audit?area=&resourceId=&userId=&from=&to=&before=` (Admin) (ADR-0052) |
| Assistant | `GET /api/assistant`, `POST /api/assistant/messages` (optional, ADR-0029) |
| Real-time | SignalR hub `/hubs/reservations`: `ReservationCreated`, `ReservationUpdated`, `ReservationCancelled`; to one user: `ReservationStartingSoon`, `ReservationReleased`, `ReservationReleaseWarning`, `ReservationEndingSoon`, `InboxMessageReceived` |
| Ops | `GET /health`, `GET /health/live` |

## Frontend setup

```bash
cd frontend
npm install
ng serve
```

Serves on `http://localhost:4200` by default, and proxies `/api` and `/hubs` to the API on
`https://localhost:7065` (`frontend/proxy.conf.json`). The app and the API then share one
origin, as they do in production, which is what lets the session cookie work (ADR-0026). The
front page lists the demo accounts in development builds only.
`ng serve --configuration docker` proxies to an API on `http://localhost:8080` instead, for an
API running in Docker (`proxy.docker.json`) - no need to edit anything.

## Running tests

```bash
dotnet test               # unit tests, plus integration tests (Docker must be running)
dotnet test --filter Category!=Integration   # unit tests only, no Docker
cd frontend && ng test    # frontend
cd frontend && npm run test:time-zones   # frontend, once per time zone (DST, UTC+05:45, ...)
```

Run the time-zone variant after touching date or time code: it sets `TZ` for each run
itself, which a `TZ=...` prefix in Git Bash on Windows silently doesn't.

The same checks run on GitHub Actions for every pull request and every push to `main`
(`.github/workflows/ci.yml`):
- backend build + tests + a check that model changes come with a migration;
- frontend: every text has its Turkish version (`npm run i18n:check`), the code is formatted
  (`npm run format:check`), the specs and the browser tests type-check, build, the page's
  security policy allows each of its scripts (`npm run csp:check`), tests, and the tests again
  in other time zones;
- the browser tests (`npm run e2e`, see `frontend/README.md`): PostgreSQL, the API with the
  Development seed and `ng serve`, driven in Chromium. A failed run keeps the Playwright report,
  the traces and both logs as an artifact for a week.
- the whole app in Docker (`docker compose --profile app`, ADR-0031): both images are built,
  and some of the browser tests run through nginx.

A PR's status checks, or the run on `main`, show whether it still builds and passes its tests.

## Project structure

```
src/
  SmartDesk.Domain/          entities, enums, constants, domain rules (reservation overlap)
                             - no framework dependencies
  SmartDesk.Application/     Features/<Area>/Commands|Queries - request, handler, validator,
                             DTO side by side (CQRS + MediatR); Common/ for the pipeline,
                             exceptions and interfaces Infrastructure implements
  SmartDesk.Infrastructure/  EF Core + PostgreSQL (DbContext, migrations, seed data),
                             ASP.NET Identity, JWT, email, the assistant's Claude client
  SmartDesk.API/             composition root, controllers, SignalR hub, error handling,
                             rate limiting, health check
tests/
  SmartDesk.Tests/           unit tests: handlers against EF Core on in-memory SQLite,
                             validators, domain rules
tools/
  SmartDesk.BookingRace/     reproduces ADR-0011's concurrency test against a running API
                             (see docs/DEMO.md)
frontend/
  src/app/features/          one folder per screen (login, dashboard, resources, ...)
  src/app/core/               interceptors, guards, shared services
docs/
  ARCHITECTURE.md, DATA_MODEL.md, API_CONTRACTS.md, DECISIONS.md, TEAM_SYNC.md
docker-compose.yml            local PostgreSQL and Mailpit; the API (`api` profile), or the API
                             and the app behind nginx (`app` profile, frontend/Dockerfile)
```

See `docs/TEAM_SYNC.md` for who owns which part of this structure.

## Photo credits

The pictures shown for each resource type are free photos from
[Unsplash](https://unsplash.com), used under the [Unsplash License](https://unsplash.com/license),
resized and re-encoded for the app (`frontend/public/images/resource-types`):

| Picture | Source |
|---|---|
| Meeting Room | [photo-1431540015161-0bf868a2d407](https://images.unsplash.com/photo-1431540015161-0bf868a2d407) |
| Desk | [photo-1518455027359-f3f8164ba6bd](https://images.unsplash.com/photo-1518455027359-f3f8164ba6bd) |
| Company Car | [photo-1549317661-bd32c8ce0db2](https://images.unsplash.com/photo-1549317661-bd32c8ce0db2) |
| Projector | [photo-1579036095242-fe07594274ca](https://images.unsplash.com/photo-1579036095242-fe07594274ca), by Chirayu Trivedi |
| Camera | [photo-1502920917128-1aa500764cbd](https://images.unsplash.com/photo-1502920917128-1aa500764cbd) |
