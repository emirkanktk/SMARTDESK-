# SmartDesk UI Demo

A 20-minute walkthrough of the Angular app, the companion to [DEMO.md](DEMO.md) (the backend
through Swagger UI). It follows the same scenario, the brief's conflict example, but in the
browser, with two windows side by side so the audience sees changes arrive live.

## Before the demo

1. Start PostgreSQL and the API as in DEMO.md, steps 1 and 3 (clean slate), but with the
   `https` launch profile, which serves `https://localhost:7065` - the address the Angular dev
   server calls:
   ```bash
   dotnet run --project src/SmartDesk.API --launch-profile https
   ```
   A bare `dotnet run` picks the `http` profile, which listens on `http://localhost:5291` only,
   and every list in the app stays empty. The browser must trust the dev certificate
   (`dotnet dev-certs https --trust`, see README).
2. Start the frontend:
   ```bash
   cd frontend && npm install && ng serve
   ```
   On a machine with only Docker, this replaces steps 1 and 2 (README, "the whole
   app in Docker"). It serves the same app at the same address:
   ```bash
   export JWT_KEY="<a long random string>"
   docker compose --profile app up -d --build
   ```
   That's a production build, so the front page doesn't list the demo accounts; step 3 does.
3. Open two windows side by side at `http://localhost:4200`: a normal one for **Ayşe**
   (`employee1@smartdesk.local`) and a private one for **Mehmet** (`employee2@smartdesk.local`).
   All passwords are `SmartDesk123!`. Both open on the front page. In Mehmet's window, **Sign
   in** and open **Calendar**. On a wide screen the links run down the left side. The language
   switch, the light/dark switch and the menu under your name are at the bottom of it.
4. The app opens in Turkish. The steps below name the English labels, so press **EN** on the
   front page in both windows, or follow along in Turkish. Step 10 shows the switch.
5. Optional, for an office that looks lived in: before step 1's `dotnet run`, run the API
   once with `-- --demo-data` (README, "A lived-in office for a demo"). The usage report then
   has six weeks to show, every floor has its plan and resources on it, and the calendars are
   busy. The steps below still work: Meeting Room A and the Board Room are kept free from now
   on. Counts differ - 28 active resources rather than 7 - and the floors already have plans,
   which step 20's upload replaces.
6. Pick a working day in the current week as `DAY` (or next week, then press **›** in the
   Calendar). Times below are local; 13:00 in Istanbul is DEMO.md's 10:00Z.

## Walkthrough

### 1. Front page, sign in and the dashboard

- Ayşe's window shows the public front page: what SmartDesk does, how booking works, and, in a
  development build only, the demo accounts. **Sign in** leads to the sign-in form. (Its
  **Forgot password?** emails a reset link; after `docker compose up -d` the mail lands in
  Mailpit at `http://localhost:8025`.)
- Sign Ayşe in with a wrong password first: "Invalid email or password." appears under the
  form - the same answer for an unknown email or a locked account.
- Then sign in properly. The dashboard opens with "Welcome, Ayşe Yılmaz", today's date and
  **Find a free resource**. Then come four counts (7 active resources on a freshly seeded
  database - Camera C-1 is in maintenance), then **Today**, **In use now** and **Your next
  reservations**.
- Point out: "today" is the browser's day. Its time zone is sent to the API (ADR-0012), so the
  day boundary is right in Istanbul and on daylight-saving days.
- Point out: nobody gets signed out mid-demo. The token lives in memory for 15 minutes, and the
  app renews it in the background from an HttpOnly session cookie, which no script can read
  (ADR-0026). A reload keeps you signed in, and signing out in one tab signs out the others.

### 2. Find a free room and book it

- **Availability** as Ayşe: `DAY` 13:00 to 14:30, type Meeting Room → Search. Only Active
  resources are listed; Camera C-1 never is. Each card shows the resource's photo, or its type's
  picture until someone uploads one (step 7). The search is in the URL, so reload keeps it.
- **Book** on Meeting Room A → the booking form opens with the room and times filled in. Add the
  note "Sprint planning", leave **Reminder** at its default, 15 minutes before → **Book** →
  toast, then My reservations. On this first booking with a reminder, the browser asks whether
  SmartDesk may show notifications: allow it, for step 6.
- In Mehmet's window, the booking appears in the Calendar without a reload (SignalR).
- **Month** in Mehmet's Calendar: the booking sits on `DAY` as "Meeting Room A · Ayşe
  Yılmaz". A day's number opens its week. The month view asks the API for the month's own days
  only, so a clock change can't push it past the 42-day limit.

### 3. The brief's conflict example

- As Mehmet, **Availability** for `DAY` 14:00-15:00: Meeting Room A is not listed. For
  14:30-15:30 it is - ranges are half-open, so back-to-back bookings are fine.
- To see the rule enforced on booking, click **+** in Meeting Room A's `DAY` cell of the Calendar
  (it starts a booking of that room), set 14:00-15:00 and **Book**: the red message reads
  "Meeting Room A is already reserved for part of that time.", exactly as the API words it,
  with **See what else is free then** to search that slot.
- Under it, **Free at another time** has the hour just before and the hour just after Ayşe's
  booking, and **Free at that time** the other meeting rooms free then, the ones as big first.
  Choose the hour after: the form takes it, and **Book** books it.
- Point out: the form checks the obvious rules itself for fast feedback, but the API decides -
  one overlap rule on the server for search, booking, updates and the calendar. The
  suggestions come with the same 409, worked out once the booking has failed, so they hold
  nothing and the next try checks again (ADR-0042).

### 4. The form's other rules

- A start more than 5 minutes ago → "The start time is in the past." (the API allows the same
  5-minute grace). End before start, or longer than 31 days, are caught the same way.
- As Ayşe, open Mehmet's entry from the Calendar → read-only: "Only Mehmet Demir or an admin can
  change this reservation."
- A reservation that has already started can only get a new end or note; the room and start are
  locked, with a note saying why.

### 5. Change and cancel

- Ayşe, **My reservations** → **Change** on the Meeting Room A booking → move the end to 15:00 →
  **Save changes**. Mehmet's Calendar shows the new time live.
- **Cancel reservation** on the same form (or **Cancel** in My reservations) → it moves to the
  Cancelled tab, and disappears from Mehmet's Calendar.

### 6. Reminders

- As Ayşe, **New reservation**: Desk 3-01, keep the suggested start (the next full or half
  hour), **Reminder** 30 minutes before → **Book**.
- The start is less than 30 minutes away, so the reminder is already due. Within 30 seconds
  Ayşe's window shows a toast such as "Desk 3-01 starts in 18 min, at 14:00.", and the desktop
  shows a notification that opens the reservation when clicked. Mehmet's window gets nothing:
  a reminder goes to the owner only.
- Point out: a background job looks every 30 seconds for reminders that are due on
  reservations that haven't started. It marks each one sent under the reservation's lock
  before pushing it, so it arrives once, however many tabs are open. Moving the start re-arms
  it (ADR-0018).

### 7. Admin

- In the private window, open the menu under Mehmet's name → **Sign out** (back to the front
  page), then sign in as `admin@smartdesk.local`. The nav now shows **Admin** and **Users**. (An
  employee who types `/admin` lands on the dashboard.)
- **Resources** → **New resource**: required fields and limits show inline, and a duplicate
  feature is refused ignoring case. **Deactivate** Meeting Room B → it no longer appears in
  Availability or the booking form, and the Calendar flags it.
- **Edit** Meeting Room A → **Choose a photo** (any JPEG, PNG or WebP on the laptop) → **Save
  changes**. From then on, the list and Ayşe's Availability cards show it. Point out: the app
  shrinks the picture before uploading it, which also drops its location data, and the API checks
  that it really is an image (ADR-0027).
- **Admin**: resource counts by status, and every reservation in a date range.
- **Usage report**, in the Admin page's header: the last 30 days by default, with quick ranges.
  Tiles for the share of office hours booked, hours booked, reservations, cancellations, the
  share of bookings cancelled and the share of check-ins missed; then each resource and type,
  **When it's busiest** - a heat map of weekdays and hours, darker where more of the resources
  were booked - and who booked the most. Point out: the office day is Monday to Friday,
  09:00-18:00 in the admin's time zone, so a room booked all day every weekday reads 100%, not
  the 27% it would against the whole week (ADR-0017); a missed check-in is one released after
  step 13's grace, so it counts what the rooms lost, not who forgot (ADR-0044).
- **Download as Excel**: the same report as a workbook - a summary, then resources, types,
  people and the hours, each a sheet, the hours coloured as on the page. Switch the app to
  Turkish and download again: the sheets and headings are Turkish too, and the numbers are
  numbers Excel can sort and sum (ADR-0045).
- **Blocked windows**, in the Admin page's header: Desk 3-01, keep the suggested times - they
  overlap Ayşe's desk booking from step 6 - reason "Desk repair". Before anything is saved, her
  booking is listed under the form with where it goes: the free desk most like it, on the same
  floor, with a few others to choose from and **Cancel it** (ADR-0070).
- Keep it → **Block**. The toast says one booking moved; Ayşe's My reservations shows the new
  desk at once, and her inbox says a resource was closed, "Desk 3-01 → Desk 3-02" (or whichever
  desk it went to), and why. Point out: a block never takes anyone's booking behind their back -
  it moves where the admin saw it would, or is cancelled only when they choose so, and its
  people are told either way (ADR-0015, ADR-0038, ADR-0070).
- The block is listed. In Ayşe's window, booking Desk 3-01 inside it says "Desk 3-01 is blocked
  for part of that time: Desk repair", Availability leaves the desk out, and the Calendar draws
  the block hatched.

### 8. Accounts and teams

- Sign out and open **Sign up** from the sign-in page. Keep **Joining my team**, fill in a new
  person with `manager@smartdesk.local` as the manager's email → **Sign up** → "Check your
  email". Signing in with it says the account is waiting for approval. In Mailpit, Zeynep has
  "… wants to join your team".
- Sign in as `manager@smartdesk.local`: the nav shows **My team**, with a Manager badge. The
  request is at the top → **Approve**, and it moves into the member list.
- **Add a team member** with **Generate** for the temporary password → the new member is listed
  with "Temporary password". Their email says the account exists, but not the password.
- Sign in as that member with the temporary password: the app opens **Choose your own
  password**, and any other address sends them back there. Point out: the API itself refuses
  everything else until then (ADR-0021). After the change they reach the dashboard, and other
  devices are signed out.
- As the manager, **Set password** on that member → their open session gets signed out at once.
- As the admin, **Users**: sign-ups waiting for approval come first. The role select makes an
  employee a manager; the team select moves employees between teams. A manager with members
  can't be demoted until the team is moved.

### 9. Team resources

- As the admin, **Resources**: the **Team** column says Meeting Room B and Projector P-1 are
  "Zeynep Kaya's team", and the rest "Shared". Point out: a resource belongs to one or more
  teams, and no team means everyone's (ADR-0022).
- **Users** → add a second manager, Okan Yıldız, with a temporary password. Sign in as Okan in
  the private window and choose a new password. Okan's **Resources** list has no Meeting Room B
  or Projector P-1, and neither Availability nor the booking form offers them.
- As Okan, **New resource**: there are no team boxes, just a note that it will belong to Okan's
  team. Create "Van" → the row says "Okan Yıldız's team", with **Edit** and **Deactivate**.
  Shared rows have no buttons, and opening one's edit address explains that only an admin can
  change it.
- In Ayşe's window, **Resources** doesn't list the Van: Ayşe is in Zeynep's team.
- As the admin, **Edit** the Van and tick **Zeynep Kaya's team** as well → **Save changes**.
  After a reload Ayşe's **Resources** lists it and it can be booked; its row reads "Okan Yıldız,
  Zeynep Kaya". Okan's **Edit** is gone: a resource that other teams use too is the admins' to
  change.

### 10. Turkish and English, light and dark

- In Ayşe's window, press **TR** (at the bottom of the sidebar, or in the top bar in a narrow
  window). The page reloads in Turkish: the navigation ("Panel", "Kaynaklar",
  "Rezervasyonlarım"), the dashboard date (e.g. "Salı 29 Eylül") and the durations ("1 sa 30 dk").
- **Yeni rezervasyon** → pick a time that overlaps one of Mehmet's bookings. The conflict
  comes back in Turkish too: the app asks the API in the language on screen. Mehmet's window
  is still in English, because the choice is kept per browser.
- **EN** switches Ayşe back. The choice stays after signing out.
- The switch next to it turns on **Dark mode**, and every screen follows at once. A first visit
  follows the system's setting. A reload never flashes white, because the theme is set before
  anything is drawn. Like the language, it's kept per browser.

### 11. Your profile

- In Ayşe's window, the menu under her name has **My profile**, **Change password** and **Sign
  out**. It's a proper menu: the arrow keys move through it, and Escape closes it.
- **My profile** shows her email and role, which an administrator changes, and her name. Change
  the first name to "Ayşe Nur" → **Save changes** → "Your name was saved." The new name shows in
  the menu and on the dashboard at once. Point out: the token is renewed with the new name in it,
  so nobody has to sign in again.
- **Change password**: the eye on a password field shows what's been typed, and hides it again
  when the form is sent. Set the name back to "Ayşe" afterwards.

### 12. The booking assistant (optional)

This step needs an Anthropic API key on the API (`Assistant:ApiKey`, see the README). Without
one there's no **Assistant** button anywhere, and nothing else changes.

- As Ayşe, **Assistant** in the corner → "A room for 4 people tomorrow at 10 for an hour". It
  looks up what's free as Ayşe, and answers with a card: the room, the time and **Reserve**.
- **Reserve** → the card says it's booked and links to My reservations, and the booking appears
  live in Mehmet's Calendar.
- Ask it to cancel that booking → a card with **Cancel reservation**, which asks first, as
  cancelling does everywhere else.
- Point out: the model can only look things up and propose. The server checks each card first,
  and nothing is booked until a person presses its button, through the same endpoint and rules
  as the booking form (ADR-0029).

### 13. Check-in with a QR code

- In a third window, sign in as the admin (`admin@smartdesk.local`), open **Resources** →
  **Board Room** → **Edit**, tick **Bookings must be checked in at the door with a QR code**
  and save. The QR code appears under the box, with **Print QR code** (a sheet with only the
  code, the room and how to use it) and the link it holds.
- As Ayşe, book Board Room for the next half hour. The booking form says the room needs a
  check-in, and **My reservations** shows "Check in at the door" with the times.
- Scanning is opening the link: paste it into Ayşe's window. The page shows her booking and a
  **Check in** button; press it. **My reservations** now says **Checked in**, and at once, with
  no reload, Mehmet's calendar ticks the booking (✓, its tooltip says when) and his dashboard
  marks it **Checked in**.
- Paste the same link into Mehmet's window: he has no booking there, so the page says so and
  offers to book.
- A release, while the audience watches: start the API with `CheckIn__GraceMinutes=1`
  beforehand (ADR-0040; 15 minutes otherwise). As Mehmet, book Board Room from the next quarter
  hour and don't check in. At the start a toast warns him that nobody has checked in yet, and
  the time it's released, a minute later. Then the booking leaves the calendars, and he gets a
  toast saying why. Every text in the app gives the setting's times.
- Point out: a booking nobody checks in to within its grace after the start is released, and
  the owner gets a toast saying why. Switching check-in on doesn't catch bookings made before,
  and switching it off stops releases at once. **Replace code** retires a printed code that
  has got around (ADR-0030).

### 14. Meetings and the inbox

- As the manager (`manager@smartdesk.local`), open **New reservation**, pick Board Room for
  tomorrow, and under **Invite people** tick Ayşe and Mehmet. The hint counts them and says
  each gets a message. **Book**: the toast adds "Your invitations were sent", and **My
  reservations** shows "No answer yet: Ayşe Yılmaz, Mehmet Demir".
- In Ayşe's window the toast arrives at once, and the **Inbox** link (the bell on a narrow
  screen) counts it. Open **Inbox**: "Zeynep Kaya invited you to a meeting", the room and the
  time. Press **I'm coming**. In Mehmet's, press **I can't come**, write why, and **Send**.
- Back as the manager: two messages, "Ayşe Yılmaz is coming to your meeting" and "Mehmet Demir
  can't come to your meeting" with his reason, and **My reservations** says "Coming: Ayşe
  Yılmaz · Can't come: Mehmet Demir".
- Move the meeting to another hour: both get "changed a meeting you're invited to" and are asked
  to answer again. Point out: the reason is only in the manager's inbox, never on the shared
  calendar, and anyone invited may check the meeting in at the door (ADR-0032).

### 15. Running over

- As Ayşe, book a free room from now until eight minutes from now (the form takes a start up to
  five minutes back). Within half a minute a card appears in the corner: "… ends at …", with
  **+15 min**, **+30 min** and **+1 h**, only those the room is free for.
- Press **+30 min**: the toast says until when, the card goes, and Mehmet's calendar shows the
  longer booking on its own. **My reservations** has **Extend** on it while it's on.
- Point out: only the end moves - a check-in still holds, nobody invited has to answer again,
  and they're told it runs longer (ADR-0033).

### 16. A door screen

- As the admin, **Edit** Board Room (check-in on) → **Set up a door screen**. The link appears
  once: open it in a third window, as if on a tablet at the door. The address loses its token,
  and the screen shows the room, free or in use, the rest of today and a QR code, with a bar
  that runs down to its change every 30 seconds.
- As Ayşe, book Board Room from now. The screen shows "In use", waiting for a check-in. Open
  the printed code's link (still on the resource form, now greyed out): **Check in** is refused,
  "Scan the code on the door screen". Now open the link in the screen's QR code: on one
  machine, `document.querySelector('.scan').dataset.url` in the screen window's console gives
  it. **Check in** works, and the screen shows **Checked in** on its next look. A link older
  than a minute is refused, "This code has expired".
- On her check-in page, **We're done: free the room** ends the booking, and the screen turns
  **Free**. Point out: a photo of the screen is good for a minute at most; five minutes before
  a release everyone on the booking is warned; and at a free room the page books it on the
  spot (ADR-0034).

### 17. A weekly meeting

- As Zeynep, **Find a free resource** → Board Room next Monday 10:00-11:00 → **Book**. Under
  **Repeat** choose **Every week**: the last day is four weeks on, and the five Mondays appear
  below, each free. Tick Thursday too: nine dates.
- As Mehmet, book Board Room on one of those Thursdays. Back as Zeynep, change the last day and
  back again: that Thursday is crossed out with why, and the button says **Book the 8 free
  dates**. Invite Ayşe and book.
- Point out: one transaction, under the room's lock, so nothing half-booked; Ayşe's inbox has one
  invitation for the series, answered once for every date ("Your answer is for this date and
  every later one"); in **My reservations** each date says how it repeats, and **Cancel this
  and later dates** ends the series early, with one message to Ayşe (ADR-0035).

### 18. The guide

- **Guide** at the bottom of the menu: the app in short parts, each with a link to its page.
  Sign in as Zeynep and then as the admin: each sees the part for their role, and the assistant's
  part appears only on a server with an assistant.

### 19. A problem at the door

This one is best on a phone: see "On a phone" in the frontend README. On one machine, a third
window does.

- As the admin, **Resources** → **QR labels**: every resource's code, eight to an A4 sheet with
  lines to cut along, check-in or not. Print one, or show the print preview. Each opens its
  resource's page.
- As Mehmet, open Board Room's code (on its form, under **Check-in**, or scanned from a label).
  The page has the room as its title, with where it is, how many it holds and what it has, and
  under it what the room is doing now - free, in use until when, or not available and why, as
  its door screen says - then its day, and **Problems here**. **Report a problem** →
  **Screen or TV**, "The TV doesn't turn on", a photo if on a phone (it opens the back camera),
  tick **It can't be used until this is fixed** → **Send the report**.
- The admin's window shows a toast at once, and **Problems** in the menu counts 1. Open it: the
  report is on top, marked as unusable, with its photo.
- As Ayşe, open the same code: the problem is listed, and choosing **Screen or TV** says it's
  already reported instead of sending it again.
- Back as the admin: **Take it out of use** → **the end of today**. It lists first the bookings
  in that time and where each goes - a free room like it, or cancelled when there's none, or
  when the admin picks **Cancel it** → **Close it**. The Calendar shows the window blocked with
  the problem as its reason, and everyone who had a booking in it has a message in their inbox
  saying where it went, or that it was cancelled, and why.
- **Mark resolved**: Mehmet's inbox says the problem he reported is resolved, and the screen asks
  whether to open Board Room again → **OK**.
- Point out: one report per problem (the same kind on the same resource while it isn't fixed,
  except "Something else"); whoever may manage the resource follows it up - the admins, or the
  manager of the one team it belongs to; photos are kept like a resource's, made smaller on the
  phone first; and a door screen's codes are keyed by the screen, so the printed code can't
  compute them (ADR-0037, ADR-0038, ADR-0039).

### 20. The floor plan

Have a picture of a floor at hand: a PNG exported from draw.io, or a photo of the evacuation
plan by the lift.

- As the admin, **Floor plan** in the menu, under Calendar → **2nd Floor**. Without a plan, its
  rooms stand on a grid and are listed under it as not on the plan yet.
- **Arrange** → **Upload a plan**: it's made smaller on the way up, and the floor takes the
  picture's shape. **Put on the plan** for Meeting Room A and B, drag each to its place, and
  nudge one with the arrow keys (Shift for bigger steps) → **Done arranging**.
- As Ayşe, **Floor plan** → **2nd Floor**: green is free, red in use, grey and dashed out of use;
  pointing at one says until when. As Mehmet, book Meeting Room A from now: in Ayşe's window it
  turns red at once.
- Choose a room: the booking form opens for it from the next quarter hour, for an hour, or from
  when it's free again. **At** shows the floor at another time, tomorrow at 10:00 say, and
  **Now** comes back.
- As Zeynep, **Arrange** offers only Meeting Room B, her team's, and no upload: the plan is the
  admins'.
- As the admin, **Usage** in the plan's toolbar: each room coloured by how much of the office's
  hours it was booked over the last 30 days, the share beside its name, and **Period** for 7 or
  90. The link under the legend opens the usage report for the same days (ADR-0059).
- Point out: a floor is the location its resources already share, so there's nothing new to set
  up; places are kept as fractions of the plan, so a sharper picture replaces it without moving
  anything; and changing a resource's location takes it off the plan (ADR-0041).

### 21. The waiting list

- As Ayşe, book Board Room for `DAY` 15:00-16:00. As Mehmet, try the same time: under the
  message, **Or wait for it** → **Join the waiting list**. My reservations opens with **Waiting
  for**: Board Room, `DAY` 15:00-16:00, number 1 in line.
- As Ayşe, cancel it. In Mehmet's window a message comes at once - "A time you were waiting for
  freed up, and it's booked for you" - the booking is in his list, and the waiting card is gone.
  Ayşe's calendar shows Board Room booked again, by Mehmet.
- Point out: it's booked, not just announced, so whoever asked first gets it; the same happens
  when a booking is released because nobody checked in, ended early or moved, or a block is
  lifted. Mehmet cancelling would offer it to the next in line (ADR-0043).

### 22. Booking rules

- As the admin, **Admin** → **Booking rules**. Office hours are Mon-Fri 09:00-18:00 in
  Europe/Istanbul; each kind of resource has empty boxes: no rules of its own yet.
- On **Desk**: longest booking `9` hours, `7` days ahead, `2` bookings per person, tick
  **Within office hours only**, **Save changes** → "Rules for Desk saved."
- As Ayşe, **New reservation**, pick Desk 3-01: under it, "Desk bookings: within office hours
  (Mon-Fri 09:00-18:00), at most 9 h long, up to 7 days ahead, at most 2 at a time per person."
  Choose 19:00-20:00 and **Book**: "Desk bookings must be within office hours: Mon-Fri
  09:00-18:00." under the time, and nothing is sent. A date eight days on says the same about
  days ahead.
- Book desks for tomorrow until Ayşe has two that haven't ended; the next one says "Desk: at most
  2 upcoming bookings per person. Cancel one first." That one comes from the API, which counts
  them under a lock, so two at once can't both get through.
- Back as the admin, clear the Desk boxes and save, for the next demo. Point out: one policy
  applies the rules to every way of booking - the form, a series, extending, the waiting list,
  the assistant - and the search and suggestions only offer what they allow (ADR-0046).

### 23. In your own calendar

- As Ayşe, **My reservations** → **Add to calendar** on an upcoming booking: an `.ics` file
  downloads, and opening it adds the booking to Outlook or the computer's calendar, with the
  room, the floor, the note and a link back to SmartDesk.
- **Calendar link** at the top of the page → the profile's **Your calendar** → **Make my
  calendar link**. The link is shown this once: **Copy link**, **Open in my calendar app** or
  **Add to Google Calendar**. Below, "No calendar has fetched it yet."
- Subscribe to it in a calendar app (Outlook: Add calendar → Subscribe from web). After its
  first fetch, the profile says when a calendar last fetched it. Book, move or cancel something
  in SmartDesk: the calendar follows at its next fetch.
- Point out: one link per person, kept only as its hash; **New link** cuts off the old one at
  once. Google Calendar and Outlook on the web fetch from the internet, so for them the app has
  to be on the internet too: a tunnel does it (frontend README, "On a phone"; ADR-0048).

### 24. A car that waits for approval

- As the admin, **Admin** → **Booking rules**, on **Company Car** tick **Wait for an Admin's
  approval**, **Save changes**.
- As Ayşe, **New reservation**, Company Car 34 SD 001 on a working day after today,
  09:00-17:00: under it, "Company Car bookings: approved by an Admin first.", no **Repeat**, and
  the button says **Ask for it**. Press it: "… is asked for …". My reservations has it under
  Upcoming, **Awaiting approval**; as Mehmet, the car at that time is taken.
- As the admin, the inbox says "Ayşe Yılmaz asks for a booking that needs your approval", and
  **Admin** shows **Approvals 1**. Open it: the car, the time, who asked and why. **Approve** -
  Ayşe's list says "Approved by …" at once, and her inbox says so. Ask for another, and this time
  **Decline** with a reason: her Cancelled tab shows it.
- Point out: a request holds its time, so the first to ask is first in line and an approval never
  meets a clash; until approved it has no reminder or check-in and isn't in the report; one
  nobody answers lapses at its start. Untick the box afterwards, for the next demo (ADR-0049).

### 25. A phone with no account

- Best on a phone that has never signed in, through the tunnel ("On a phone" in the frontend
  README): scan Board Room's code from step 13, or one on **QR labels**. On one machine, paste
  the link into a private window.
- The room's own page opens, not the sign-in form: where it is, what it has, whether it's free
  or in use and until when, as its door screen says it - times only, nobody's name.
- With a booking of Board Room starting within ten minutes, Ayşe's say: "The booking from …
  is waiting for its check-in" and **Check in**. Press it: the room is kept for it, and Ayşe's
  **My reservations** says **Checked in** at once.
- **Report a problem**, as in step 19: it goes in without an account, and on **Problems** the
  admin sees "Reported at the door, without an account".
- **Sign in** at the bottom comes back to the same page, signed in, with booking on the spot.
- Point out: the code shows someone is at the door, and that's what a check-in is for, so no
  account is needed - but then a photo of a printed code checks in anyone's booking, which a
  door screen's changing code stops (ADR-0050).

### 26. Favourites

- As Ayşe, **Resources**: every row has a star. Star Meeting Room A and Board Room, then tick
  **Favourites only**: those two are left.
- The dashboard has **Your favourites**, each saying what it's doing now - free until when, in use
  until when, or not available - with **Book**, which opens the form with it picked. In the form,
  the favourites come first among the resources.
- Point out: they're kept with the account, so the phone has the same stars; and only what she
  may use can be starred (ADR-0051).

### 27. Who changed what

- As the admin, **Admin** → **History**: every change, the newest first - what and which, who
  and when, and each field before and after. The steps above are in it: Ayşe's bookings, the
  car approved, a problem reported "by someone without an account", a booking nobody checked in
  to released by "SmartDesk, by itself".
- **What** → **Bookings**, a person under **Who**, or some days under **From** and **To** narrow
  it; **Show older** goes further back.
- From **Resources**, open Board Room's edit page: **History** beside **Back to resources** shows
  only Board Room's, with its bookings. Change its capacity, save, and look again: the old number
  and the new.
- Point out: the saves write it themselves, in the same transaction, so no way of changing
  something is left out and nothing rolled back is in it; a password or a QR code only shows that
  it changed (ADR-0052).

### 28. On the home screen

- Run a production build: the whole app in Docker ("the whole app in Docker" in the README), or
  `npx ng build` and `npm run serve:build` in place of `ng serve` (frontend README). Open it on a
  phone through a tunnel to its port, as in step 25, or in Chrome or Edge on the computer.
- Chrome's menu: **Install app**; on an iPhone, **Share**, then **Add to Home Screen**. It opens
  from the home screen on its own, without the browser's bars.
- Turn on airplane mode and open it again: it opens, saying it's offline, and nothing can be
  booked until the network is back.
- Point out: it keeps the app, never the bookings, which always come from the server; and a new
  release asks to reload, while a door screen takes it by itself (ADR-0054).
- On the phone, the bar at the bottom: the dashboard, the floor plan, **Book** in the middle and
  your bookings. **Menu** slides up with every other screen, and a dot on it when there's
  something unread. The floor plan keeps its size and scrolls sideways; the status bar takes the
  top bar's colour, in either theme (ADR-0055).

### 29. Notifications on the phone

- The API needs its VAPID keys ("Optional: notifications on phones and browsers" in the README).
  On the phone, in the app opened from its home screen, as Ayşe: **Profile**, then
  **Notifications**: **Turn on for this device**, and allow them when the phone asks. **Send a
  test**: it arrives on the lock screen within seconds.
- Lock the phone. On the computer, as the manager, book a room for 30 minutes from now inviting
  Ayşe: the invitation reaches her lock screen at once, and tapping it opens her inbox. Her own
  booking with a 15-minute reminder lights the phone up 15 minutes before it starts.
- Without opening the app, look at its icon on the home screen: it shows 1, the unread
  invitation (ADR-0058). Open the inbox and read it, and the number goes.
- Point out: the notification is encrypted for the phone alone, so Apple's push service carries
  it without being able to read it; the API sends it itself, with no account at Apple or Google
  (ADR-0056). **Sign out** turns them off for that phone.

### 30. Face ID instead of a password

- On the phone, at the tunnel's address the API has as `App__FrontendUrl`, as Ayşe: **Profile**,
  then **Passkeys**. The name already says "iPhone": type her password, **Add a passkey**, and
  look at the phone when Face ID asks. It's listed, "synced to your other devices".
- **Sign out**, and on the sign-in page tap **Sign in with a passkey**: the phone offers Ayşe's
  passkey, Face ID again, and the dashboard opens. No email, no password.
- On the computer, at `http://localhost:4200`, Windows Hello does the same. A passkey belongs to
  the address it was made at, so the computer's and the phone's are two.
- Point out: the passkey signs only for SmartDesk's own address, so a look-alike site gets nothing
  it can use; the server keeps only the public key; adding one asks for the password, so a stolen
  session can't plant one; and the checks are ASP.NET Core Identity's own, new in .NET 10
  (ADR-0057). As the admin, **History** shows the passkey added under its name.

### 31. Signing out a phone from the computer

- Ayşe is signed in on the phone and on the computer. On the computer: **Profile**, then
  **Signed-in devices**: "Edge · Windows" marked **This device**, and "Safari · iPhone", signed in
  with a passkey, with when each was last used.
- **Sign out** beside the iPhone and confirm. Within seconds the phone, untouched, shows the
  sign-in page: "Your session has expired. Please sign in again."
- Point out: for a lost phone or a shared computer there's no need to change the password;
  **Sign out everywhere else** ends every other device at once. The phone's tokens stop on the
  server at once, and its open app finds out over its live connection (ADR-0061).

### 32. Hearing of a sign-in on a new device

- Ayşe has notifications on on the computer (**Profile** > **Notifications**). Sign in as her on
  the phone, in a browser she hasn't used SmartDesk in (or a private window).
- The computer shows "New sign-in: Safari · iPhone" with the time and "with a password". Click
  it: **Profile** opens at **Signed-in devices**, where the iPhone is listed and can be signed
  out. Mailpit (http://localhost:8025) has the same as an email, in Ayşe's language, with the
  link.
- Sign out on the phone and in again: nothing is sent this time, the browser is known now.
- Point out: the browser is known by a cookie of its own, kept as a hash, not by its address or
  its User-Agent, so two laptops with the same browser are still two; the email reaches Ayşe
  even if someone else is in her account; an account's first browser isn't told of
  (ADR-0062).

### 33. Who's in the office

- As Zeynep (the manager): **Who's in**. Today's people are listed with what each booked, a desk
  all day, a room for an hour, and the meetings they said they'd come to, "Meeting organized by
  Zeynep Kaya"; "Your team" marks hers, and the count says how many of them are hers.
- **›** to tomorrow, then **My team**: is the team in together? Type a name to find someone.
  Choose a place: the floor plan opens at that floor and time.
- In another window, Ayşe books a desk for that day: Zeynep's list shows her within seconds.
- Point out: it's the bookings arranged by person, nothing new about anyone - the dashboard
  already names who booked what; only resources Zeynep may use count; a booking still waiting
  for approval, or released, doesn't bring anyone in (ADR-0063).

### 34. A screen in the lobby

- As the admin: **Admin** > **Lobby screens**, name it "Entrance", leave **The whole office**, and
  **Set up the screen**. The link is shown once: **Open it here** (on a second monitor or a TV,
  full screen with F11).
- The screen shows each meeting room in big type, green **Free until 14:00**, red **In use until
  12:30**, the meetings coming up today, the free desks on each floor, how many people are in
  today, and a QR code: scan it with the phone to open SmartDesk.
- Book a room for now on the laptop: within half a minute the screen turns it red.
- Back on **Lobby screens**, the screen shows as **On now**. **Take down**: the screen says it
  isn't set up any more.
- Point out: nobody is signed in on the TV, and it shows no names; it proves itself with a token
  of its own, kept only as a hash, like a door screen; it keeps the TV from going dark
  (ADR-0064).

### 35. Telling the whole office

- As the admin: **Admin** > **Announcements**. Title "Breakfast on Friday", a line of text, pick
  **Good news**, and **A week**. The card beside the form shows it as it will look on the
  dashboard, changing as you type and as you pick its kind.
- Tick **Also send it to the phones with notifications on** and **Post it**.
- On the phone, signed in as Ayşe with notifications on, the notification comes in:
  "Announcement: Breakfast on Friday"; tapping it opens the dashboard, where the card is at the
  top. On a phone, several announcements sit in a row to swipe through.
- **×** hides it for Ayşe: it stays hidden on that device until it ends, and stays on everyone
  else's dashboard.
- With the lobby screen of step 34 open, the announcement runs along its top within half a
  minute, in big type; with several, they take turns, with dots for how many.
- Back on **Announcements**, **Take down**: it goes from every dashboard and the lobby screen.
  **History**, **Announcements** shows who posted it and when.
- Point out: it's an Admin's to post, each person's to hide, and never the colour alone - each
  kind has its icon and its name (ADR-0065).

### 36. Who's where on the floor

- As Ayşe: **Floor plan**, 5th Floor, now. The places in use show who's there in initials:
  Ayşe's own in indigo, with a halo, her team's - Zeynep's, Mehmet's - in teal, anyone else's
  in grey; the legend says which is which. Hover a place, or hear it with a screen reader:
  "Desk 5-02 is in use until 17:30, by Zeynep Kaya from your team".
- Under the plan, **Who's here** lists everyone on the floor then, Ayşe first, then her team.
  Choose a place there: the plan brings it into sight and makes it pulse. On the phone the plan
  scrolls sideways to it.
- In **Who's in**, choose someone's place: the floor plan opens at it, pointing it out.
- Point out: it's what the calendar already shows - who booked what - put where it is; the
  team comes from one call and the names from the bookings the plan loads anyway, so it stays
  live; and never the colour alone (ADR-0066).

### 37. Which day the office is full

- As Ayşe: **Dashboard**, **Weekly occupancy**. A column for each workday of this week, as
  many people as are in that day: Zeynep's team - hers - at its foot in teal, everyone else
  in grey above it, and a dot under the days Ayşe is in. Today has a band of its own; the
  days gone are dimmed.
- Hover a column: "18 people, 7 from your team, you're in". **Next week** shows the next one;
  **Table** says the same in rows.
- Choose a day: Who's in opens at it.
- In another window, book a desk for tomorrow as Mehmet: within a moment tomorrow's column
  grows by one, in teal.
- Point out: seven numbers from the server, not a week of bookings; counted as Who's in
  counts; drawn by the dataviz method - thin columns, numbers on their caps, a table to read
  instead (ADR-0067).

### 38. A visitor at the door

- As Ayşe: **Visitors**. Name "Deniz Kaya", company "Acme", leave the time (the next half
  hour), a note "Ask for me at the front desk.", tick **Welcome them on the lobby screens**, and
  **Register and get the invitation**.
- The invitation is shown once: on a phone, **Share** opens its share sheet - a message, a chat,
  an email; on the laptop, **Copy link**, or scan the QR code with the phone.
- On the phone, not signed in: "Hello, Deniz Kaya", "Ayşe Yılmaz is expecting you", the time and
  the note. Tap **I'm here**: "Welcome! Ayşe Yılmaz knows you're here, since 10:21."
- On the laptop, Ayşe hears at once: a toast, "Your visitor is here: Deniz Kaya (Acme)", and the
  row turns to **Here since 10:21**; with notifications on, her phone says so too, and tapping
  it opens **Visitors**.
- With the lobby screen of step 34 open: within half a minute, "Welcome, Deniz! Ayşe will be
  right with you." in big type, for ten minutes. First names only.
- On the phone, **I'm leaving**: "Goodbye, and thank you for coming." The welcome goes from the
  lobby, and Ayşe's row says **Left at**.
- As the admin: **Visitors** > **Reception today** lists everyone's visitors today, with whose
  guest each is. **Arrived** lets in a visitor without a phone, and their host's inbox says
  "System Admin let your visitor in".
- Point out: the visitor needs no account and no app, only the link; it proves itself with a
  token of its own, kept only as a hash, and opens nothing but that visit; the host is told
  once, however the arrival was said; and the visitor's name goes a month after their day, kept
  out of the history (ADR-0069).

### 39. The office closed for a holiday

- As Ayşe, book Desk 3-01 for 10:00-11:00 on a workday a week or so on, and Board Room for
  15:00-16:00 the same day.
- As the admin, **Admin** → **Booking rules** → **Days the office is closed**. Pick that day, why
  "Founders Day", tick **It closes early** and leave 13:00. Under the form: "Bookings it runs
  into: 1", the Board Room one, **Cancelled**; the desk at 10:00 isn't there - the morning stays
  open. Untick it: both are listed now, and the button says **Close it, cancelling or cutting
  short the bookings (2)**. Press it: "The office is closed on ... Bookings cancelled or cut
  short: 2.", and the day is listed with **All day**.
- As Ayşe: two inbox messages, "System Admin closed the office, so a booking you're on was
  cancelled", with "Founders Day" quoted; with notifications on, her phone says so too.
  **New reservation** for that day: "The office is closed on ...: Founders Day." under the start,
  before anything is sent. The **Calendar** says "Closed: Founders Day" under the date and offers
  no **+** that day; **Who's in** for that day says the office is closed; the dashboard's
  **Weekly occupancy** says **Closed** over its column.
- As the admin, **Public holidays in Turkey**, year 2027: sixteen days, the eves from 13:00,
  19 May with both its names, each with its bookings. **Close the office on the holidays to come
  (16)** adds them all.
- Back as the admin, **Open again** on Founders Day for the next demo; the holidays can stay.
  Point out: the closing is shown before it's saved and nothing happens to a booking the admin
  didn't see; one rule in the booking policy keeps every way of booking off a closed day - the
  form, a series, extending, the waiting list, the assistant; and closing takes every resource's
  lock, so no booking slips in while it's being closed (ADR-0071).

### 40. The morning summary, and choosing what comes

- Needs step 29: Ayşe's phone with notifications on. As Ayşe, have a booking today that hasn't
  ended - Desk 5-02 for the afternoon, say - and as Mehmet, her teammate, one too. As Ayşe,
  **Visitors**: expect someone today.
- The summary goes at 08:30 on a workday. To show it later in the morning, restart the API with
  `MorningSummary__At` a minute or two ahead (`10:47`, say; from 05:00 to 12:00); if one went
  today already, delete today's row of `MorningSummaryDays` first. On the minute Ayşe's locked
  phone shows **Today at the office**: "13:00–17:00 Desk 5-02 · Your team in the office: 1 ·
  Visitors you're expecting: 1". Tapping it opens the dashboard.
- On the phone, **Profile** → **What you're notified about**: each kind, ticked, with what it
  covers; the summary's says 08:30. Untick **Meetings**, tick **Quiet hours** - from 22:00
  until 07:00, on the office's clock - and **Save choices**.
- On the computer, as the manager, invite Ayşe to a meeting: her inbox has the invitation, her
  phone stays dark. Tick **Meetings** again and the next one comes.
- Point out: the choices are the account's, so they hold on every device; a notice about the
  account - a sign-in on a new device - always comes; what's turned off or quiet isn't sent
  later, the inbox has it anyway; and the summary goes once a day, even with two servers, and
  not on a day the office is closed (ADR-0072).

### 41. Everything kept about you, in one file

- As Ayşe, **Profile** → **Your data** → **Download my data**: "Your data was downloaded as
  smartdesk-my-data-....json." Open it in any text editor: her account and manager, where she's
  signed in and with what, her passkeys, the devices with notifications on - by the push
  service only - her bookings with whom she invited, the meetings she was invited to and her
  answers, her inbox, the visitors she expected, and the history of what she did and of what
  an admin did to her account. Every time is on the office's clock.
- Search it for the password: the history says it was set, as `***`; there's no hash, token or
  key anywhere.
- Point out: KVKK article 11 gives everyone the right to learn what's kept about them, to be
  answered within 30 days; here it takes a press, any time, without asking anyone. Five a minute
  at most, since it reads every table she's in (ADR-0073).

### 42. Erasing a former employee

- Before the demo, as the admin, add an employee on **Users** - Leyla Ayrılan, say - sign in
  as her once, book a desk for next week with a note, and have the manager invite her to a
  meeting. Back as the admin, **Disable** her.
- On **Users**, **Disabled**: an active account has no **Erase personal data**; hers has. Press
  it: the question says it's for good and what goes. **OK**: "The personal data of Leyla Ayrılan
  was erased." Her row is now **Former user**, no email, "Personal data erased" with the date,
  and nothing to press.
- As the manager, the meeting has one person fewer; Leyla's desk is free again, and whoever
  was waiting for it is offered it. Signing in with her email and password says they're wrong.
- **History**, **Accounts**: her account's entries are all there - added, password changed,
  disabled, and one more, "Personal data erased" - but her name reads "set" or "replaced", and
  the account is **Former user**. Her desk booking's note reads the same way.
- Point out: KVKK article 7 says personal data goes once there's no reason left to keep it;
  the account stays so the past still adds up - who booked what, who reported a problem - but
  nobody can tell who that was. It can't be undone, so it waits until the account is disabled,
  and a manager's team has to go somewhere else first (ADR-0074).

### 43. Your usual desk, in one tap

- Before the demo, as Ayşe, book Desk 3-01 twice - for two days next week, 09:00-18:00. (In the
  data `--demo-data` makes, the generated employees book a desk of their own most days, so any
  of them has the card already.)
- Her dashboard now has **Your usual desk**: Desk 3-01, 3rd Floor, and the next five days the
  office is open at 09:00-18:00 - today from the next quarter hour, a public holiday skipped.
  The two days she booked say **Booked** with a tick.
- Press **Book** on today: "Booked: Desk 3-01, Today ...". The day turns green; **Your next
  reservations** has it too.
- As Mehmet, book Desk 3-01 for an hour on one of her other days. Back as Ayşe, within a moment
  that day says "Taken. Free instead:" with **Book Desk 3-02** - a desk she starred would come
  first, then one on the same floor. One press books that one instead.
- Point out: nothing to set up - the desk and the time come from what she books, and the
  reminder from the last time. It keeps to every rule a booking keeps to: closed days, how far
  ahead, office hours (ADR-0075).

## Talking points

- **Structure:** standalone components and signals, one folder per screen, typed API clients in
  `core/services` returning the DTOs from `docs/API_CONTRACTS.md` as-is.
- **Cross-cutting in one place:** two interceptors attach the token and turn every failure into
  one error shape; 0/403/404/5xx raise a toast, 400/409 go to the screen that knows what to say.
  A 401 renews the token once and tries again; only the API saying the session is over signs
  out (ADR-0026). Route guards hide admin screens, but the API re-checks roles.
- **Live updates:** one hub connection per session (`ReservationHubService`). The dashboard
  refetches on an event, since its numbers come from the server; the Calendar, My reservations
  and Admin patch their lists by id, keep events that arrive mid-load, and refetch after a
  reconnect. Reminders come over the same connection, addressed to the owner only.
- **Times:** picked in local time, sent as UTC, shown back in local time. An unchanged time is
  sent back exactly as the API gave it, since the pickers drop seconds.
- **Tests:** over 900 unit tests, also run in six time zones (`npm run test:time-zones`) - that
  is how a UTC+05:45 half-hour bug was found. The browser tests (Playwright) sign in, book,
  clash, watch live updates and scan every screen with axe. CI runs both, and the backend's
  tests, on every pull request.
- **Accessibility:** every screen passes an axe-core WCAG 2.1 AA scan, in both themes. Text
  colours keep 4.5:1 contrast on their backgrounds, and the signed-out pages have a main
  landmark.
- **Logs:** each request is a line in Seq (`http://localhost:5341`, `docker compose up -d seq`)
  with its status, time and user, and every value in a message a field: `StatusCode >= 400`
  lists what went wrong, newest first, and a `UserId` everything one person did (ADR-0053).
- **A limit, said up front:** a photo of a printed QR code checks in from anywhere, as long as
  the code isn't replaced, and with no account needed at the door, anyone's booking (ADR-0050);
  checking in proves you hold the code, not that you're at the door.
  **Replace code** retires a code that got around, and a door screen closes the gap: its code
  changes every 30 seconds, so a photo of it works for a minute at most (ADR-0030, ADR-0034,
  ADR-0039).

## If something goes wrong

| Symptom | Cause / fix |
|---|---|
| Lists stay empty, console shows a certificate or network error | The API isn't on `https://localhost:7065` (started without `--launch-profile https`?), or the dev certificate isn't trusted - see "Before the demo". |
| Changes don't appear in the other window | Check the console for SignalR errors and reload; after a reconnect, screens refetch on their own. |
| No reminder toast | The reservation had already started when the reminder came due, or no window was signed in as the owner at that moment - reminders aren't queued for later. |
| Toast but no desktop notification | The browser's notification permission is blocked for `localhost:4200`; allow it in the site settings. The form's hint says so too. |
| A new block doesn't show in the Calendar | Blocks send no live events - reload, or move to another week and back. |
| "Your session has expired" | The session ended: 14 days without use (30 days at most), a password change, or an admin's change to the account. Sign in again. |
| No **Assistant** button | The API has no `Assistant:ApiKey`. The assistant is optional, and everything else works without it. |
| Something failed and the screen doesn't say why | Find the request in Seq at `http://localhost:5341` (`docker compose up -d seq`): `StatusCode >= 400` lists the failures, newest first, each with its user, and its `RequestId` the lines written meanwhile (ADR-0053). |
| The phone can't open a QR code | The code carries the API's `App:FrontendUrl`, `localhost` by default, which a phone can't reach. Open a tunnel, which a phone reaches from any network, or use the computer's IP on the same Wi-Fi, and set `App__FrontendUrl` to that address (frontend README, "On a phone"). |
| On a phone, a reload asks to sign in again | Over plain http the phone doesn't keep the session cookie, which is `Secure`. A tunnel gives https and keeps it. |
| Old bookings from rehearsals | Clear them as in DEMO.md, step 3. |
