# SmartDesk API Contracts

Planned HTTP surface, written ahead of implementation so frontend work can start against a
stable contract. Update this file in the same PR as any endpoint you add, rename, or
change the shape of - it is the source of truth for what the API looks like, not the
controller code.

All endpoints are under `/api`. Authenticated endpoints expect `Authorization: Bearer
<jwt>`. Error responses use `application/problem+json` (RFC 7807 `ProblemDetails`). Messages
are in English or Turkish, as `Accept-Language` asks (see Languages under Conventions); the
examples below are the English ones.

## Auth

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| POST | `/api/auth/login` | none | `LoginCommand` | body: `{ email, password }` → `{ accessToken, expiresAt, passwordChangeRequired }`, and a new **session** in the `smartdesk_session` cookie, with the browser's own token in `smartdesk_device` (see Sessions below). 400 if a field is missing/malformed, 401 on wrong credentials. With the right password, 403 for an account that isn't active yet or any more (see below). `passwordChangeRequired: true` means the password was set by someone else and must be changed first (ADR-0021). |
| POST | `/api/auth/refresh` | none (the session cookie) | `RefreshSessionCommand` | no body → the same answer as login, for the session in the cookie, whose refresh token is replaced. 204 when there's no cookie at all: nothing to renew, and no failed request for a guest's browser to show. 401 `"Your session has ended. Sign in again."`, and the cookie deleted, when its session ended, expired, or was used from a copy (see Sessions). Not rate limited. |
| POST | `/api/auth/logout` | none (the session cookie) | `LogoutCommand` | no body → 204. Ends the cookie's session on the server, so its access tokens stop working too, and deletes the cookie. Fine without a session, and fine twice. |
| POST | `/api/auth/register` | none | `RegisterCommand` | body: `{ firstName, lastName, email, password, managerEmail? }` → **202** for valid input, whether or not the email already has an account. Without `managerEmail`: a **Manager** who waits for an Admin's approval (ADR-0020). With it: an **Employee** asking to join that manager's team, who waits for that manager's approval (ADR-0021). 400 for missing/malformed fields (`managerEmail` must be a valid address and not the applicant's own), or with `Password`: Identity's reasons for refusing it. |
| GET | `/api/auth/me` | any authenticated user | `GetCurrentUserQuery` | → `{ id, firstName, lastName, email, roles: string[] }`. Also answers while a password change is required. |
| PUT | `/api/auth/me` | any authenticated user | `UpdateProfileCommand` | body: `{ firstName, lastName }` → 200 with the profile, as `GET` answers it. The user's own name: trimmed, required, at most 100 characters, no line breaks (the sign-up rules). Their sessions go on, and tokens issued from then on carry the new name; the app renews its session right away. The email and the role are changed by an Admin. 403 while a password change is required. |
| POST | `/api/auth/change-password` | any authenticated user | `ChangePasswordCommand` | body: `{ currentPassword, newPassword }` → 200 `{ accessToken, expiresAt, passwordChangeRequired: false }` - a **new token and a new session cookie**: every session of the account ends, this one included, and a new one starts for this browser (ADR-0021, ADR-0026). 400 with `CurrentPassword`: "The current password is wrong.", or with `NewPassword`: Identity's reasons, or "Choose a password different from the current one.". Answers while a password change is required. Shares the sign-in rate limit. |
| POST | `/api/auth/forgot-password` | none | `ForgotPasswordCommand` | body: `{ email }` → **202** always, whether or not an account has this email. For one that does, a reset link is emailed. 400 for a malformed email. |
| POST | `/api/auth/reset-password` | none | `ResetPasswordCommand` | body: `{ email, token, newPassword }` (email and token come from the emailed link) → 204. 400 with `Token`: "This reset link is invalid or has expired. Ask for a new one." (wrong, used, expired, or another email's token), or with `NewPassword`: Identity's reasons for refusing the password. |

- Login failures all return the same 401 `"Invalid email or password."` - unknown email,
  wrong password and locked-out account are deliberately indistinguishable. Five failed
  attempts lock the account for five minutes (ASP.NET Core Identity defaults).
- On top of that, one client (IP) can make at most `RateLimiting:LoginPermitsPerMinute`
  login attempts per minute - 10 by default, 60 in Development. Beyond that the API answers
  **429** with a `Retry-After` header (seconds) and a ProblemDetails body: `"Too many
  sign-in attempts. Please wait a minute and try again."`. The lockout protects one
  account; this limit protects against one client trying many accounts.
- **Sessions (ADR-0026).** Signing in starts a session that outlives the short access
  tokens issued under it:
  - The access token lasts `Jwt:AccessTokenLifetimeMinutes` (15 by default). The app keeps it
    in memory only, and renews it with `POST /api/auth/refresh` shortly before it expires.
  - The session is identified by a refresh token that only ever travels in the
    `smartdesk_session` cookie: `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api/auth`. No
    script can read it, and it goes nowhere but the renew and sign-out calls. Responses that
    carry tokens are `Cache-Control: no-store`.
  - Signing in, with the password or a passkey, also writes the `smartdesk_device` cookie
    (ADR-0062): a random token the browser is known by to the accounts that signed in on it,
    locked down like the session's but kept for 400 days (`Max-Age`), and left by signing out.
    A sign-in on a browser the account doesn't know, when it knows another, is emailed to its
    owner and sent to their devices with notifications on (`New sign-in: Safari · iPhone`), with
    a link to Profile > Signed-in devices. An account's first browser isn't told of; renewing
    and changing the password don't look at the browser.
  - Each renewal replaces the refresh token. The one it replaced still works for
    `Sessions:ReuseGraceSeconds` (30), so two tabs renewing at once both get through. Used
    after that, it can only be a copy, and the whole session ends.
  - The replacement is atomic: of two renewals with the same token at the same moment, one
    replaces it, and the other gets an access token with no `Set-Cookie`, since the first
    answer brings the new token to the same browser.
  - The app keeps the user signed in when a renewal gets no answer (status 0, 5xx), and tries
    again; only an answer from the API (401) ends the session there.
  - A session ends after `Sessions:IdleDays` (14) without a renewal, after `Sessions:MaxDays`
    (30) in any case, on sign-out, and when the password changes or the account is switched
    off.
  - Every access token names its session (`sess`), and the API refuses a token whose
    session has ended, so signing out takes effect on the server at once, not when the token
    expires.
  - The server keeps only a SHA-256 hash of the refresh token.
- Token claims: `sub` (user id), `email`, `given_name`, `family_name`, one `role` claim per
  role (`Admin` / `Manager` / `Employee`), `sst` - a digest of the account's security
  stamp when the token was issued (ADR-0021) - and `sess`, the session it was issued under
  (ADR-0026). The user's team and a pending password change
  are never read from the token; the server looks them up on each request.
- **Account status (ADR-0020).** Signing in with the right password to an account that can't
  be used answers 403 with a message to show as-is: `"Your account is waiting for approval.
  We'll email you when it's ready."` or `"Your account has been disabled. Contact your
  administrator."`. A wrong password still gets the plain 401, so these
  say nothing to someone guessing emails.
- **A token only works while its account does.** On every request the token's user must
  still be Active, hold exactly the roles the token lists, and have the security stamp the
  token was issued under. Once an account is disabled, its role changes or its password changes
  (by the owner, a reset link, or a temporary password), its existing tokens get **401** on the
  next request (the answer is cached for up to 30 seconds, and dropped at once when SmartDesk
  itself makes the change), and its open real-time connections are cut. The frontend sends the
  user back to sign in.
- **Temporary passwords (ADR-0021).** An account created by an Admin or a Manager, or given a
  temporary password by one, must choose its own password first. Until it does, every endpoint
  except `GET /api/auth/me` and `POST /api/auth/change-password` answers **403** with
  `"code": "password-change-required"` in the ProblemDetails. The temporary password is never
  emailed; the owner is only told that it was set.
- **Sign-up (ADR-0020, ADR-0021).** Without `managerEmail`, a new email becomes a Manager
  account with status `PendingApproval`; the applicant gets a "we've received your sign-up"
  email and every active Admin gets one linking to `{App:FrontendUrl}/admin/users`. With
  `managerEmail`, it becomes a pending Employee: if the address is an active Manager's, the
  request joins their team and that manager is emailed a link to `{App:FrontendUrl}/team`;
  otherwise (unknown, not a manager, disabled or still waiting) it has no team and every active
  Admin is emailed, with the address the applicant typed. The applicant's email is the same
  either way, so the form can't be used to find out who the managers are. An email that already has
  an account changes nothing: its owner gets a "you already have an account" email instead,
  and the answer is the same 202. Password rules are checked before the email is looked up,
  so a weak password is refused the same way in both cases. Shares the sign-in rate limit.
- **Password reset (ADR-0019).** The emailed link is
  `{App:FrontendUrl}/reset-password?email=…&token=…`, where the token is URL-safe. It works for
  2 hours, and only once: a reset changes the account's security stamp, which the token is tied
  to. A successful reset also ends a lockout. `forgot-password` answers in the same time
  whether or not the account exists, because the email is queued rather than sent inline.
  Both endpoints share the sign-in rate limit above.

## Passkeys (ADR-0057)

Signing in with Face ID, a fingerprint or Windows Hello instead of a password. The device makes
and keeps the key; ASP.NET Core Identity checks what it signs. Making one and signing in with one
are two calls each: the options, whose `token` goes back with the browser's answer.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/auth/passkeys` | any authenticated user | `GetMyPasskeysQuery` | → `[{ id, name, createdAt, synced }]`, newest first. `id`: the credential's id, base64url. `synced`: kept by a password manager that copies it to the owner's other devices (iCloud Keychain, Google Password Manager) |
| POST | `/api/auth/passkeys/creation-options` | any authenticated user | `StartPasskeyCreationCommand` | body `{ password }` → `{ options, token }`: `options` is WebAuthn's `PublicKeyCredentialCreationOptionsJSON`, for `PublicKeyCredential.parseCreationOptionsFromJSON`. 400 with `Password`: "The password is wrong." - counted as a failed sign-in, lockout included. 409 `passkeys-full` with 10 already. Shares the sign-in rate limit |
| POST | `/api/auth/passkeys` | any authenticated user | `AddPasskeyCommand` | body `{ credential, token, name }`: `credential` is what `navigator.credentials.create()` gave, as its `toJSON()` writes it; `name` 1-50 characters, trimmed → **201** `{ id, name, createdAt, synced }`. 400 with `Credential` when it doesn't check out, or "This passkey request has expired. Try again." for a token that's over 5 minutes old, used already, from another address or another account's; 409 `passkeys-full` |
| DELETE | `/api/auth/passkeys/{id}` | any authenticated user | `RemovePasskeyCommand` | → 204; 404 when the caller has no passkey with that id. Sessions it started go on |
| POST | `/api/auth/passkeys/request-options` | none | `StartPasskeySignInCommand` | no body → `{ options, token }`: `PublicKeyCredentialRequestOptionsJSON` naming no account, so the device offers the passkeys it has for this site. Shares the sign-in rate limit |
| POST | `/api/auth/passkeys/sign-in` | none | `PasskeySignInCommand` | body `{ credential, token }`, from `navigator.credentials.get()` → the same answer and session cookie as `POST /api/auth/login`. 401 with what went wrong: "This passkey request has expired. Try again.", "This passkey isn't on a SmartDesk account any more. Sign in with your password, and delete it from your device." or "The passkey couldn't be checked. Try again, or sign in with your password."; 403 for an account that isn't active, as signing in with a password. Shares the sign-in rate limit |

- **The page's address.** Every call that makes options or checks an answer reads the request's
  `Origin`, which a browser always sends with a POST. It must be an address the app is served at,
  `App:FrontendUrl` or one of `Cors:AllowedOrigins`, or the answer is **403** "Passkeys can't be
  used at this address. Open SmartDesk at its usual address.". Its host is the passkey's relying
  party (`rp.id`, `rpId`): a passkey works only on the domain it was made on. The answer must
  come from that same address, not from a frame inside another site.
- **The token** is encrypted and signed by the API (Data Protection) and carries the challenge's
  state, the ceremony, the address and, for adding one, the account. It's good for 5 minutes,
  for one answer.
- **What a passkey must be:** kept on the device (`residentKey: "required"`) and unlocked by the
  person (`userVerification: "required"`: Face ID, a fingerprint, the device's PIN). SmartDesk
  asks for no attestation.
- **Signing in** with one does what signing in with a password does: the account checks above,
  the language remembered, a session (ADR-0026). A password lockout doesn't stop it. Its
  signature counter and backup state are saved each time.
- The history (ADR-0052) keeps each passkey added or removed as a `Passkey` entry: the
  account's id and the passkey's name.

## Signed-in devices (ADR-0061)

The caller's own sign-in sessions (ADR-0026): which devices their account is signed in on, and
signing one or all the others out from here.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/auth/sessions` | any authenticated user | `GetMySessionsQuery` | → `[{ id, userAgent, method, startedAt, lastActiveAt, current }]`: the sessions a renewal would still accept (not ended, not expired, begun under the current password). `current` first, the others by `lastActiveAt`, newest first. `method`: `"Password"` or `"Passkey"`; it and `userAgent` (the browser's own, at most 512 characters) are null for a session from before they were noted. `lastActiveAt`: the sign-in or the latest renewal |
| DELETE | `/api/auth/sessions/{id}` | any authenticated user | `EndSessionCommand` | → 204. The session's tokens stop working at once and the user's live connections are cut, so the app open on that device finds out (ADR-0021). 404 when the caller has no open session with that id. The caller's own works too, as a sign-out without clearing the cookie |
| POST | `/api/auth/sessions/end-others` | any authenticated user | `EndOtherSessionsCommand` | no body → `{ ended }`: how many sessions it ended, every one but the caller's. The password stays as it is |

## Your data (ADR-0073)

A copy of everything SmartDesk keeps about the caller, as a file to save: the right of access in
KVKK (Law 6698) article 11, without a request to anyone.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/auth/me/data` | any authenticated user | `GetMyDataQuery` | → 200, `application/json` as an attachment, `smartdesk-my-data-2026-12-14.json` (the office's date), `Cache-Control: private, no-store`. 429 after 5 a minute (`RateLimiting:DataExportPermitsPerMinute`) |

```jsonc
{
  "generatedAt": "2026-12-14T12:00:00+03:00", // every time on the office's clock, with its offset
  "timeZone": "Europe/Istanbul",
  "account": { "id", "firstName", "lastName", "email", "role", "status", "manager", "createdAt", "language" },
  "signIns": [{ "startedAt", "lastActiveAt", "endedAt", "expiresAt", "method", "browser" }], // kept a month after they end
  "browsers": [{ "firstSeenAt", "lastSeenAt" }],             // known to the account (ADR-0062)
  "passkeys": [{ "name", "createdAt", "synced" }],
  "notificationDevices": [{ "pushService": "web.push.apple.com", "savedAt" }],
  "notificationChoices": null,                                // or as saved (ADR-0072)
  "calendarLink": { "createdAt", "lastFetchedAt" },           // or null
  "favourites": [{ "resource", "addedAt" }],
  "bookings": [{ "id", "resource", "start", "end", "status", "note", "reminderMinutes", "checkedInAt",
                 "releasedAt", "requestedAt", "decidedAt", "declineReason", "seriesId",
                 "invited": [{ "name", "response" }] }],
  "invitations": [{ "bookingId", "resource", "start", "end", "status", "organizer", "response",
                    "respondedAt", "declineReason" }],
  "series": [{ "id", "frequency", "interval", "daysOfWeek", "until", "createdAt" }],
  "waitingList": [{ "resource", "start", "end", "addedAt" }],
  "inbox": [{ "kind", "from", "resource", "start", "end", "note", "reason", "receivedAt", "readAt" }],
  "problemReports": [{ "resource", "category", "description", "blocking", "status", "hasPhoto",
                       "reportedAt", "resolvedAt" }],
  "visitors": [{ "name", "company", "expectedAt", "note", "welcomeOnLobby", "arrivedAt", "leftAt" }],
  "history": [{ "at", "what", "action", "label", "byMe", "changes": [{ "property", "old", "new" }] }]
}
```

- Lists newest first; kinds by their English names, as everywhere in the API. Indented, with
  Turkish letters as they are, for a person to read as well as a program.
- `history`: what the caller did, and what was done to their account - its name, email, status,
  manager, password and roles - by whoever (`byMe`), as the history keeps it (ADR-0052): a
  password as `***`.
- Never in it: a password's hash, a token or its hash, a device's push address or keys, a
  passkey's key or id, a photo's bytes - only whether there is one. Nor the request logs (Seq),
  which carry the user's id and go by their own retention.

## Users (Admin)

Every account, for Admins (ADR-0020). An account is returned as:

```json
{
  "id": "…", "firstName": "Mehmet", "lastName": "Demir", "displayName": "Mehmet Demir",
  "email": "employee2@smartdesk.local", "role": "Employee", "status": "Active",
  "managerId": "…", "managerName": "Zeynep Kaya", "createdAt": "2026-09-28T07:20:00Z", "teamSize": 0,
  "mustChangePassword": false, "language": "tr", "erasedAt": null
}
```

`role` is one of `Admin`, `Manager`, `Employee`; `status` one of `Active`, `PendingApproval`,
`Disabled`. `managerId`/`managerName` are set only for an Employee in a team; `teamSize` is
the number of Employees whose manager this account is, requests to join included;
`mustChangePassword` is true until the owner replaces a temporary password. `language` (`"en"`,
`"tr"` or null) is what the account's emails are written in: the language it last signed in
with (ADR-0023). `erasedAt` is when an Admin erased the account's personal data (ADR-0074): it is
then Disabled for good, `firstName`, `lastName` and `email` are empty, and `displayName` is
"Former user" ("Eski kullanıcı" in Turkish) - as it is everywhere else the person appears.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/users?status=&role=&search=` | Admin | `GetAccountsQuery` | → `[account]`. Sign-ups waiting for approval first, then by name. `search` matches name or email, case-insensitive. Unknown `role` → 400. |
| POST | `/api/users` | Admin | `CreateAccountCommand` | body: `{ firstName, lastName, email, role, password, managerId? }` → 201 with the account. Active, with `password` as a temporary password the Admin hands over; the owner must change it at first sign-in, and is emailed that the account exists (without the password). 400 with `Password`: Identity's reasons. `managerId` only for an Employee, and must be an active Manager (400 otherwise). Email already used → 409. |
| POST | `/api/users/{id}/approve` | Admin | `ApproveAccountCommand` | optional body `{ managerId }` puts an Employee into that team on the way (400 if not an active Manager; 409 for a Manager sign-up) → 200 with the account, now Active; the owner is emailed. 409 unless it's waiting for approval. |
| POST | `/api/users/{id}/reject` | Admin | `RejectAccountCommand` | → 204. Deletes the waiting sign-up (so the email can sign up again) and emails the applicant. 409 unless it's waiting for approval - a used account is disabled instead. |
| PATCH | `/api/users/{id}/role` | Admin | `ChangeAccountRoleCommand` | body: `{ "role": "Manager" }` → 200 with the account. Becoming a Manager or Admin takes an Employee out of their team. 409 for: your own account; a sign-up waiting for approval; a Manager who still has team members (`"Zeynep Kaya still has 2 team member(s). Move them to another manager or remove them from the team first."`); the last active Admin. Same role again is a no-op. |
| PATCH | `/api/users/{id}/manager` | Admin | `AssignManagerCommand` | body: `{ "managerId": "…" }` or `{ "managerId": null }` → 200 with the account. Moves an Employee into that Manager's team, or out of any team. 409 if the account isn't an Employee; 400 (`managerId`) if the manager isn't an active Manager. |
| POST | `/api/users/{id}/disable` | Admin | `SetAccountStatusCommand` | → 200 with the account, now Disabled: it can't sign in, and its tokens stop working. 409 for your own account, a sign-up waiting for approval (approve or reject it instead), or the last active Admin. Already disabled is a no-op. Reservations are kept. |
| POST | `/api/users/{id}/enable` | Admin | `SetAccountStatusCommand` | → 200 with the account, Active again. |
| POST | `/api/users/{id}/erase` | Admin | `ErasePersonalDataCommand` | → 200 with the account, now a former user (ADR-0074, KVKK art. 7). For good: the name, email, password and language go, and every way of signing in - sessions, browsers, passkeys; so do their notification devices, calendar link, notification choices, favourites, places in waiting lists, inbox, and visitors still expected. Their bookings that haven't ended are cancelled - the people invited get a message from the Admin, and the time goes to the waiting list - and they're taken off meetings still to come. Their bookings' notes and decline reasons, why they couldn't come to meetings, the notes in messages about their meetings and their visitors' notes are cleared. What happened stays, under "Former user": past bookings, check-ins, problems they reported, announcements. In the history (ADR-0052) every entry stays, but their name and email in their account's entries, the notes and reasons in their bookings' and invitations' entries become `"***"`, and their account's and passkeys' entries lose their labels; one more entry says when (`ErasedAt`). 409 unless the account is disabled (`"Only a disabled account's personal data can be erased. Disable it first."`) - so never your own - and for a Manager whose team still has members or resources (the same messages as for a role change). |
| POST | `/api/users/{id}/password` | Admin | `SetTemporaryPasswordCommand` | body: `{ password }` → 200 with the account. A temporary password the owner must replace at their next sign-in; all their sessions end, a lockout is lifted, and they're emailed that it happened (without the password). 400 with `Password`: Identity's reasons (nothing changes then). 409 for your own account (change it under your account instead) or a sign-up waiting for approval. |

All of them: unknown `id` → 404, non-Admin → 403. Every change to an erased account - enabling it, a
password, a role, a team, erasing it again - is a 409: `"This account's personal data has been erased, so it
can't be changed any more."`; and `search` never finds one.

## Team (Manager)

A Manager's own team (ADR-0020). An account outside the caller's team - another team's member,
another Manager, an Admin - answers **404**, the same as an id that doesn't exist.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/team` | Manager | `GetMyTeamQuery` | → `[account]` (shape above): requests to join the team (`PendingApproval`) first, then the members by name |
| POST | `/api/team/members` | Manager | `AddTeamMemberCommand` | body: `{ firstName, lastName, email, password }` → 201 with the new account: an Active Employee in the caller's team, with a temporary password (as for `POST /api/users`). Email already used → 409. |
| POST | `/api/team/requests/{id}/approve` | Manager | `ApproveAccountCommand` | → 200 with the account: a request to join the caller's team, now an Active member; the applicant is emailed. 409 unless it's waiting. |
| POST | `/api/team/requests/{id}/reject` | Manager | `RejectAccountCommand` | → 204. Deletes the request and emails the applicant. |
| DELETE | `/api/team/members/{id}` | Manager | `RemoveTeamMemberCommand` | → 204. Takes them out of the team; the account stays, without a team, until an Admin moves or disables it. 409 for a request to join (approve or reject it instead). |
| POST | `/api/team/members/{id}/disable` | Manager | `SetAccountStatusCommand` | → 200 with the account; as for `/api/users/{id}/disable` |
| POST | `/api/team/members/{id}/enable` | Manager | `SetAccountStatusCommand` | → 200 with the account |
| POST | `/api/team/members/{id}/password` | Manager | `SetTemporaryPasswordCommand` | body: `{ password }` → 200 with the account; as for `/api/users/{id}/password` |

## Resource types

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/resource-types` | any authenticated user | `GetResourceTypesQuery` | → `[{ id, name }]`, sorted by name, for populating forms/filters |

Types are reference data seeded by migration: Meeting Room, Desk, Company Car, Projector,
Camera (fixed ids, same in every environment). There's no endpoint to add types yet.

## Booking rules (ADR-0046)

What each kind of resource may be booked for, as an Admin sets it, and when the office is open.
Every way of booking keeps to them: booking, moving, a series, running longer and the waiting
list; and so does everything that offers times: the availability search, the suggestions after
a clash, and the extension options.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/booking-rules` | any authenticated user | `GetBookingRulesQuery` | the office's hours, each kind's rules (by name), how far a kind's rules may go, and the days the office is closed from its today on (ADR-0071) |
| PUT | `/api/booking-rules/office-hours` | Admin | `UpdateOfficeHoursCommand` | body `{ timeZone, opensAt, closesAt, workdays }` → 200 with the office's hours |
| PUT | `/api/booking-rules/types/{id}` | Admin | `UpdateResourceTypeRulesCommand` | body `{ maxDurationMinutes, maxDaysAhead, maxActivePerUser, officeHoursOnly, requiresApproval }` → 200 with the kind's rules; null leaves a rule unset. 404 for a kind that isn't there |

```json
{
  "officeHours": {
    "timeZone": "Europe/Istanbul",           // IANA
    "opensAt": "09:00:00", "closesAt": "18:00:00",
    "workdays": ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"],
    "description": "Mon-Fri 09:00-18:00"     // in the language of Accept-Language
  },
  "types": [                                 // by name
    { "resourceTypeId": "…", "name": "Company Car", "maxDurationMinutes": null, "maxDaysAhead": null,
      "maxActivePerUser": 1, "officeHoursOnly": false, "requiresApproval": true },
    { "resourceTypeId": "…", "name": "Desk", "maxDurationMinutes": 540, "maxDaysAhead": 7,
      "maxActivePerUser": 2, "officeHoursOnly": true }
  ],
  "bounds": { "maxDurationMinutes": 44640, "maxDaysAhead": 180, "maxActivePerUser": 100 },
  "closedDays": [                            // from the office's today on, earliest first (ADR-0071)
    { "id": "…", "date": "2026-10-28", "name": "Republic Day Eve", "closesAt": "13:00:00" },
    { "id": "…", "date": "2026-10-29", "name": "Republic Day", "closesAt": null }
  ]
}
```

- **`maxDurationMinutes`**: the longest a booking may last, 15 minutes to 31 days, in quarter hours.
- **`maxDaysAhead`**: how many days after today, on the office's calendar, a booking may start:
  0 is today only, 7 up to the end of the same weekday next week. At most 180.
- **`maxActivePerUser`**: how many bookings of the kind one person may have that haven't ended,
  those waiting for approval too, 1 to 100. They're the owner's, even when an Admin books or moves them; moving a
  booking within its kind isn't one more. It holds for bookings made at once (ADR-0011).
- **`officeHoursOnly`**: a booking starts and ends within the office's hours, on one workday.
- **`requiresApproval`**: a booking waits for an Admin's approval, unless an Admin makes it
  (ADR-0049, see Approvals). Left out of the body, it's false.
- **Office hours**: `opensAt` and `closesAt` on the quarter hour (`"08:30"` or `"08:30:00"`),
  closing after opening, on at least one workday. The usage report measures against them too.
- A rule left unset leaves only the rules for every booking (31 days long, 180 days ahead), which
  a kind's rules can only tighten. Bookings already made stay as they are when the rules change;
  shortening one is always allowed.

**Booking rules - errors**

| Status | When |
|---|---|
| 400 | a time the kind's rules don't allow, on the field it's about: `EndDateTime` too long (`"Desk bookings can last at most 9 hours."`), `StartDateTime` too far ahead (`"Desk bookings can start at most 7 days ahead."`, `"Desk bookings can only be made for today."`) or outside office hours (`"Desk bookings must be within office hours: Mon-Fri 09:00-18:00."`); for a series, `Recurrence.Until` reaching too far (`"… end the series sooner."`). Setting them: a value out of bounds, a time not on the quarter hour, closing before opening, no workday, an unknown time zone |
| 403 | setting them, for anyone but an Admin |
| 409 | the owner already has as many bookings of the kind as allowed (`code: "booking-limit"`, `"Desk: at most 2 upcoming bookings per person. Cancel one first."`; for a series, `"… and this series would make 4."`) |

## Closed days (ADR-0071)

The days the office is closed - public holidays, and any other an Admin closes - on the office's
calendar. Shut from the day's midnight, or `closesAt` on a day it closes early, to the next
midnight: nothing of any kind can be booked then, by any way of booking (`StartDateTime`: `"The
office is closed on Thursday 29 October 2026: Republic Day."`, `"The office closes at 13:00 on
Wednesday 28 October 2026: Republic Day Eve."`, ahead of the office hours' refusal); a series'
dates then are skipped with `code: "office-closed"`; the availability search finds nothing; a
visit can't be expected then (`ExpectedAt`).

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/closed-days?from&to` | any authenticated user | `GetClosedDaysQuery` | earliest first; `from` (`2026-12-01`) is the office's today when left out, `to` leaves no end |
| GET | `/api/closed-days/plan?date&closesAt` | Admin | `GetClosedDayPlanQuery` | what closing `date` - all day, or from `closesAt` (`13:00`) - would do to its bookings: `{ bookings: [...] }` |
| POST | `/api/closed-days` | Admin | `CreateClosedDayCommand` | body `{ date, name, closesAt?, cancelReservations? }` → 201 with the day |
| DELETE | `/api/closed-days/{id}` | Admin | `DeleteClosedDayCommand` | → 204: open again. The bookings closing it took stay as they are. 404 for a day that isn't closed |
| GET | `/api/closed-days/holidays/{year}` | Admin | `GetPublicHolidaysQuery` | Turkey's public holidays in `year`, with what closing each would do |
| POST | `/api/closed-days/holidays` | Admin | `AddPublicHolidaysCommand` | body `{ year, cancelReservations? }` → 200 with the days closed: the year's holidays still to come that the office isn't closed on yet ([] when there's none) |

```json
{ "id": "…", "date": "2026-10-28", "name": "Republic Day Eve", "closesAt": "13:00:00" }  // null: all day
```

A booking in a plan - each `Confirmed` or `Pending` one the day runs into from now on:

```json
{
  "reservationId": "…", "resourceId": "…", "resourceName": "Desk 3",
  "userId": "…", "userDisplayName": "Ayşe Yılmaz",   // null when the account is gone
  "startDateTime": "2026-10-28T07:00:00Z", "endDateTime": "2026-10-28T12:00:00Z",
  "status": "Confirmed",
  "people": 3,                                       // its owner and everyone invited
  "endsAt": "2026-10-28T10:00:00Z"                   // cut short to this; null: cancelled
}
```

A public holiday:

```json
{ "date": "2026-10-28", "name": "Republic Day Eve", "closesAt": "13:00:00",
  "added": false,    // the office is closed that day already
  "past": false,     // gone: it can't be closed any more
  "bookings": 2 }    // how many bookings closing it would cancel or cut short
```

- **A day**: from the office's today to 732 days on; `name` 1-150 characters, no control
  characters; `closesAt` on the quarter hour, after midnight.
- **What becomes of a booking**: one that starts before the office shuts is cut short to end when
  it does, one that starts after is cancelled; one under way on a day closed today ends now. One
  that has ended stays as it was. Its owner and everyone invited, but not the Admin, get a
  `CancelledByClosedDay` or `ShortenedByClosedDay` inbox message with the day's name as its
  reason, and a push; every screen hears `ReservationCancelled` or `ReservationUpdated`.
- **Holidays**: Law 2429's - New Year, 23 April, 1 May, 19 May, 15 July, 30 August, 29 October,
  Ramazan Bayramı (3 days) and Kurban Bayramı (4) - with each religious holiday's eve and 28
  October closed from 13:00. Named in the language of `Accept-Language`; a date two of them share
  is one, both names joined with ` · `. Known for 2026 and 2027.

**Closed days - errors**

| Status | When |
|---|---|
| 400 | `Date` in the past (`"Choose today or a day to come."`) or too far ahead; `Name` empty, too long or with control characters; `ClosesAt` not on the quarter hour, or midnight; `Year` not known (`"Turkey's public holidays are known for 2026, 2027."`); `to` before `from` |
| 403 | anything but reading them, for anyone but an Admin |
| 404 | opening a day that isn't closed |
| 409 | `code: "closed-day-has-bookings"`: bookings run into it and `cancelReservations` wasn't sent - look at the plan, then send it (also when bookings keep arriving while it's closed); `code: "closed-day-exists"`: the office is closed that day already - open it again first to change it |

## Resources

**Teams (ADR-0022).** A resource belongs to one or more managers' teams, or to none, which
makes it shared by everyone. A team's members and its manager may see and book its resources;
nobody else may, apart from Admins, who see and manage everything. For anyone else, another
team's resource behaves as if it didn't exist: it's left out of every list and search, and asking
for it by id, booking it or blocking it answers **404**. A resource several teams share is booked
first come, first served, under the usual overlap rule.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/resources` | any authenticated user | `GetResourcesQuery` | optional query params `resourceTypeId`, `status`. Every status unless filtered (the Resources screen shows inactive ones greyed out), but only resources the caller may use. |
| GET | `/api/resources/{id}` | any authenticated user | `GetResourceByIdQuery` | 404 if it doesn't exist or belongs to other teams. For the edit form. |
| GET | `/api/resources/available` | any authenticated user | `GetAvailableResourcesQuery` | query params: `startDateTime`, `endDateTime`, optional `resourceTypeId`, `minCapacity`. Rules below. |
| POST | `/api/resources` | Admin or Manager | `CreateResourceCommand` | body: `{ name, resourceTypeId, capacity, location, description?, features?: string[], teamIds?: guid[], checkInRequired?: bool }` → 201 with `Location` header. Always created `Active`. An Admin chooses `teamIds` (none: shared; each must be an active Manager's, 400 otherwise). A Manager's resource always belongs to their own team only; naming another team is 403. `checkInRequired`: see Check-in below. |
| PUT | `/api/resources/{id}` | Admin or Manager | `UpdateResourceCommand` | body: the POST fields (without `teamIds`) plus `status`. Full replace: omitting `features` removes them all, and omitting `checkInRequired` switches check-in off. A Manager may edit only a resource that belongs to their team alone; a shared resource, or one other teams share, is 403. Teams don't change here. A `status` other than `Active` follows the PATCH rule below (409 while bookings are still to come). |
| PATCH | `/api/resources/{id}/status` | Admin or Manager | `ChangeResourceStatusCommand` | body: `{ "status": "Inactive" }` → 200 with the resource. Changes only the status, so an Activate/Deactivate button can't overwrite another admin's edit the way a full PUT can. Same status again is a no-op. `Maintenance` or `Inactive` is refused with 409 (`code: "resource-has-reservations"`, `"2 confirmed reservation(s) on Camera C-1 from now on. Cancel or move them first."`) while `Confirmed` reservations on it are still to start; past and running ones don't count, and going back to `Active` is always allowed (issue #41, ADR-0024). A Manager, as for PUT. |
| PATCH | `/api/resources/{id}/teams` | Admin | `SetResourceTeamsCommand` | body: `{ "teamIds": ["…"] }` → 200 with the resource. Replaces its teams; `[]` makes it shared. Each id must be an active Manager's (400 otherwise), at most 20. Existing reservations are kept. |
| GET | `/api/resources/{id}/photo` | any authenticated user | `GetResourcePhotoQuery` | The photo's bytes, as `image/jpeg`, `image/png` or `image/webp`. 404 when it has none, or for another team's resource. `Cache-Control: private, no-cache` with an `ETag`: send `If-None-Match` and an unchanged photo is a 304. The app adds `?v={photoUpdatedAt}`, which the API ignores, so a browser never offers an older photo (ADR-0027). |
| PUT | `/api/resources/{id}/photo` | Admin or Manager | `SetResourcePhotoCommand` | `multipart/form-data` with the file in the field `photo` → 200 with the resource. Sets or replaces it. A JPEG, PNG or WebP of at most 2 MB and at most 4096 pixels on a side, recognised by its first bytes and its size read from its header, whatever name or type the upload gives (400 on `Photo` otherwise; no SVG). The request itself may be up to 8 MB, so a photo a little over the limit still gets that message. Who may: as for PUT. |
| DELETE | `/api/resources/{id}/photo` | Admin or Manager | `RemoveResourcePhotoCommand` | 204. Its type's picture shows instead; removing a photo that isn't there is fine. Who may: as for PUT. |
| POST | `/api/resources/{id}/check-in` | any authenticated user | `CheckInCommand` | body: `{ "code": "…" }`, the secret from the resource's QR code → 200 with the reservation, `checkedInAt` set. Checks in the caller's own booking of this resource whose check-in is open now; checking in twice is fine. Errors under Check-in below. |
| GET | `/api/resources/{id}/check-in-code` | Admin or Manager | `GetCheckInCodeQuery` | → 200 `{ "code": "…", "url": "https://…/check-in/{id}?code=…", "doorScreenSince": null }`: the QR code to print, and since when a door screen is set up (ADR-0034), when one is. `url` is built from `App:FrontendUrl`, like the links in emails. Every resource has a code, check-in on or off. Who may: as for PUT (403 otherwise). The secret appears nowhere else. |
| POST | `/api/resources/{id}/check-in-code` | Admin or Manager | `ReplaceCheckInCodeCommand` | → 200 with a new `{ code, url }`. The printed code stops working at once. Who may: as for PUT. |
| POST | `/api/resources/{id}/door-screen` | Admin or Manager | `SetUpDoorScreenCommand` | → 200 `{ "url": "https://…/door/{id}#<token>", "setUpAt": "…" }`: a link for the screen at the door, shown this once (only the token's hash is kept). From now on only the screen's changing code checks in. Again: a new link, and the old screen stops. Who may: as for PUT. See Door screen. |
| DELETE | `/api/resources/{id}/door-screen` | Admin or Manager | `TurnOffDoorScreenCommand` | → 204. The screen's link stops working, and the printed code checks in again. Twice: nothing to do. |
| PUT | `/api/resources/{id}/position` | Admin or Manager | `SetResourcePositionCommand` | body: `{ "x": 0.25, "y": 0.6 }` → 200 with the resource: its place on its floor's plan, as fractions of the plan's width and height from its left and top edges (ADR-0041). `{ "x": null, "y": null }` takes it off. Both 0-1, or both null (400 on `Position` otherwise). Who may: as for PUT. See Floor plans. |

Every resource endpoint returns the same shape:

```json
{
  "id": "…", "name": "Meeting Room A",
  "resourceTypeId": "…", "resourceTypeName": "Meeting Room",
  "capacity": 8, "location": "2nd Floor",
  "status": "Active",            // "Active" | "Inactive" | "Maintenance"
  "description": null,
  "features": ["TV", "Video Conference"],
  "teams": [{ "id": "…", "managerName": "Zeynep Kaya" }],  // [] = shared by everyone
  "photoUpdatedAt": "2026-10-05T08:00:00.123456Z",         // null = no photo of its own
  "checkInRequired": false,                                // bookings must be checked in at the door
  "position": { "x": 0.25, "y": 0.6 }                      // on its floor's plan; null = not placed
}
```

`photoUpdatedAt` says when the photo last changed, never the photo itself, so lists stay small;
the photo comes from `GET /api/resources/{id}/photo`.

**Validation (400):** `name` and `location` required, max 200 chars; `description` max 1000;
`capacity` 1-1000; `resourceTypeId` must exist; at most 20 `features`, each 1-100 chars, no
duplicates ignoring case and surrounding spaces (`"TV"` and `" tv"` clash).

**Availability rules** (`/api/resources/available`):
- Only `Active` resources the caller may use are returned; `Inactive` / `Maintenance` never are.
- A resource with a block (see Resource blocks) overlapping the window isn't returned either.
- A resource is excluded if it has a `Confirmed` reservation overlapping
  `[startDateTime, endDateTime)`. Ranges are half-open, so back-to-back bookings are fine:
  a reservation ending at 11:00 does not block a search starting at 11:00. Cancelled
  reservations never block.
- `endDateTime` must be after `startDateTime`; the window can be at most 31 days.
- `startDateTime` can be at most 180 days ahead, as for a booking (400 otherwise).
- A resource whose kind's rules don't allow the window isn't returned: a desk booked within
  office hours only isn't available at 20:00 (see Booking rules).
  `minCapacity`, if given, must be positive. Past windows aren't rejected here (it's a
  read-only search); creating a reservation in the past is rejected by
  `CreateReservationCommand`.
- The result is a snapshot. A slot shown as free can be taken a second later, so
  `POST /api/reservations` re-checks and can still answer 409.
- Send times as UTC (`2026-10-05T11:00:00Z`). An explicit offset (`+03:00`) is converted
  correctly, and a time without an offset is treated as UTC.

## Favourites (ADR-0051)

The resources someone starred to book them quickly: their own, kept with their account.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/favorites` | any authenticated user | `GetFavoritesQuery` | the caller's favourites, by name, as `ResourceDto`s like `GET /api/resources`: those they may use (another team's is left out until it's theirs again), whatever their status |
| PUT | `/api/favorites/{resourceId}` | any authenticated user | `AddFavoriteCommand` | → 204, also when it's starred already. 404 for a resource the caller may not use, or none. 409 `favorites-full` with 30 starred already: `"You can keep up to 30 favourites. Remove one before you add another."` |
| DELETE | `/api/favorites/{resourceId}` | any authenticated user | `RemoveFavoriteCommand` | → 204, also when it isn't starred |

## Floor plans (ADR-0041)

A floor is a `location` the resources share ("5th Floor"). An Admin uploads a picture of it, and
whoever may edit a resource places it on the picture (`PUT /api/resources/{id}/position`). The
location travels in the query string, as the resources spell it.

| Method | Path | Auth | Handler | Notes |
|---|---|---|---|---|
| GET | `/api/floor-plans` | any authenticated user | `GetFloorsQuery` | → the floors of the resources the caller may use, by location: `[{ "location": "5th Floor", "resources": 4, "placed": 3, "plan": { "width": 1600, "height": 900, "updatedAt": "…" } }]`, `plan` null without one. An Admin also gets plans no resource is on yet (`resources: 0`). |
| GET | `/api/floor-plans/image?location=` | any authenticated user | `GetFloorPlanImageQuery` | the picture, as `image/jpeg`, `image/png` or `image/webp`, with the same caching as a resource's photo (`ETag`, 304). For anyone who may use a resource on that floor, and for Admins; 404 otherwise, as for no plan. |
| PUT | `/api/floor-plans/image?location=` | Admin | `SetFloorPlanImageCommand` | `multipart/form-data` with the file in the field `plan` → 200 with the floor. Sets or replaces it; the location needn't have resources yet. A photo's rules: JPEG, PNG or WebP, at most 2 MB and 4096 pixels a side, recognised from its bytes (400 on `Plan`); `location` required, max 200 (400 on `Location`). |
| DELETE | `/api/floor-plans/image?location=` | Admin | `RemoveFloorPlanImageCommand` | 204. The resources keep their places, for the next plan; removing none is fine. |

A resource's place is cleared when its `location` changes: it was on another floor's plan.

## Reservations

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| POST | `/api/reservations` | any authenticated user | `CreateReservationCommand` | body: `{ resourceId, startDateTime, endDateTime, note?, reminderMinutes?, attendeeIds? }` → 201. The owner is always the caller. `reminderMinutes`: 5, 15, 30 or 60, or null / omitted for no reminder (see Real-time). `attendeeIds`: who's invited (see Meetings). Another team's resource is 404 (ADR-0022). |
| POST | `/api/reservations/series` | any authenticated user | `CreateReservationSeriesCommand` | body: create's fields plus `{ recurrence: { frequency, interval, daysOfWeek?, until, timeZone }, skipConflicts? }` → 201 `{ series, booked, skipped }`: a booking that repeats, every date at once (ADR-0035). See Series. |
| GET | `/api/reservations/series/preview?resourceId=&startDateTime=&endDateTime=&frequency=&interval=&daysOfWeek=&until=&timeZone=` | any authenticated user | `GetSeriesPreviewQuery` | → 200 `{ dates: [{ startDateTime, endDateTime, free, code, reason }] }`: the dates a series would have, and which are free. `daysOfWeek` once for each day. Same rules as booking it; nothing is held. |
| GET | `/api/reservations/{id}` | any authenticated user | `GetReservationByIdQuery` | one reservation, any status; 404 if it doesn't exist. For the edit form and for opening a calendar entry. Your own reservation always; anyone else's only on a resource you may use (404 otherwise, ADR-0022). |
| PUT | `/api/reservations/{id}` | owner or Admin | `UpdateReservationCommand` | body: `{ resourceId, startDateTime, endDateTime, note?, reminderMinutes?, attendeeIds? }` - full replace → 200, so leaving `reminderMinutes` out turns the reminder off, and leaving `attendeeIds` out takes everyone off the list. Rules below. |
| POST | `/api/reservations/{id}/end` | owner or Admin | `EndReservationCommand` | → 200: a booking under way ends now, so the room is free at once (ADR-0034). 409 for one that hasn't started (cancel it instead), is cancelled or is over. |
| POST | `/api/reservations/{id}/cancel` | owner or Admin | `CancelReservationCommand` | → 200 with the cancelled reservation. Idempotent: cancelling an already-cancelled reservation is a no-op, not an error, and sends no second event. |
| POST | `/api/reservations/{id}/cancel-following` | owner or Admin | `CancelFollowingCommand` | → 200 with the dates cancelled now: this date of a series and every later one still to come; dates already cancelled or over stay as they are, so again it's `[]`. 409 for a booking that doesn't repeat (`"This booking doesn't repeat."`) or is over. See Series. |
| GET | `/api/reservations/mine` | any authenticated user | `GetMyReservationsQuery` | the caller's reservations - upcoming, past and cancelled - oldest start first |
| GET | `/api/reservations/invited` | any authenticated user | `GetMyInvitationsQuery` | other people's `Confirmed` meetings the caller is invited to and that aren't over, soonest first (ADR-0032) |
| GET | `/api/reservations/invitees` | any authenticated user | `GetInviteesQuery` | who the caller may invite: `[{ id, name, email }]`, by name - a Manager's active team members, every active account for an Admin, nobody for an Employee |
| GET | `/api/reservations/{id}/extension` | owner or Admin | `GetExtensionOptionsQuery` | `{ minutes: [15, 30, 60] }`: how much longer it can run, only what ends before the resource's next booking or blocked window, within its kind's rules; empty when it can't (ADR-0033) |
| POST | `/api/reservations/{id}/extend` | owner or Admin | `ExtendReservationCommand` | body: `{ minutes }` (15, 30 or 60) → 200 with the reservation, its end that much later. See Running over. |
| POST | `/api/reservations/{id}/response` | someone invited | `RespondToInvitationCommand` | body: `{ response: "Accepted" \| "Declined", reason?, following? }` → 200 with the meeting. Declining needs a `reason` (max 500), which goes to the organizer only. `following: true` on a date of a series answers it and every later date the caller is invited to (ADR-0035). See Meetings. |
| GET | `/api/reservations/{id}/calendar` | owner or someone invited | `GetReservationCalendarQuery`, then `ICalendarWriter` | the booking as an iCalendar file to add to a calendar app (ADR-0048): `text/calendar`, named `smartdesk-2026-10-06.ics`, in the language of `Accept-Language`. Anyone else gets 404. See Calendar. |
| GET | `/api/reservations?from=&to=&resourceId=&resourceTypeId=` | any authenticated user | `GetReservationsQuery` | the calendar: the reservations overlapping `[from, to)`, `Confirmed` and `Pending` approval, optionally for one resource or type, earliest first. `to` must be after `from`, at most 42 days apart - a six-week month grid - plus an hour, because six local weeks that cross the autumn clock change are 42 days and an hour (400 otherwise). Everyone sees who booked what - it's a shared office calendar. Only reservations on resources the caller may use (ADR-0022). |

Every reservation endpoint returns this shape; it is also the payload of the SignalR events:

```json
{
  "id": "…", "resourceId": "…",
  "resourceName": "Meeting Room A", "resourceTypeId": "…", "resourceTypeName": "Meeting Room",
  "resourceLocation": "2nd Floor",
  "userId": "…",
  "startDateTime": "2026-10-05T10:00:00Z", "endDateTime": "2026-10-05T11:30:00Z",
  "status": "Confirmed",          // "Confirmed" | "Cancelled" | "Pending" (waiting for approval, ADR-0049)
  "note": "Sprint planning",
  "reminderMinutes": 15,           // null when no reminder is set
  "checkInRequired": true,         // has to be checked in at the door, or it's released
  "checkedInAt": null,             // when the owner checked in
  "releasedAt": null,              // when it was released because nobody did (status is then "Cancelled")
  "checkedInBy": null,             // who checked it in: the owner or someone invited (ADR-0034)
  "checkedInByName": null,
  "userDisplayName": "Ayşe Yılmaz", // who booked it: "First Last", or the email if both are blank
  "attendees": [                   // who's invited, by name (ADR-0032); usually empty
    { "id": "…", "name": "Mehmet Demir", "response": "Accepted" }  // "Pending" | "Accepted" | "Declined"
  ],
  "series": null,                  // the rule of the series it's one date of (ADR-0035), see Series
  "requestedAt": null,             // approval (ADR-0049): when it last went to an Admin; null if it never needed one
  "decidedAt": null,               // when it was approved or declined, or lapsed undecided at its start
  "decidedBy": null,               // the Admin who decided, and their name; null when it lapsed
  "decidedByName": null,
  "declineReason": null            // why it was declined
}
```

A reservation appears in a calendar range exactly when it would block a booking of that range
(same half-open overlap rule as availability and create).

**Create - errors**

| Status | When |
|---|---|
| 400 | `endDateTime` not after `startDateTime`; `startDateTime` more than 5 minutes in the past, or more than 180 days ahead (ADR-0024); longer than 31 days; `note` over 500 chars; `reminderMinutes` not one of 5, 15, 30, 60; a time its kind's rules don't allow (see Booking rules) |
| 404 | the resource doesn't exist |
| 409 | the resource isn't `Active` (`code: "resource-unavailable"`, `"Camera C-1 can't be reserved right now (status: Maintenance)."`), it has a block overlapping the range (`code: "resource-blocked"`, `"Meeting Room A is blocked for part of that time: Projector replacement"`), or it already has a reservation overlapping `[startDateTime, endDateTime)`, `Confirmed` or `Pending` approval (`code: "reservation-overlaps"`, `"Meeting Room A is already reserved for part of that time."`); the caller already has as many bookings of the kind as its rules allow (`code: "booking-limit"`) |

The 409 detail is written to be shown to the user as-is. Overlap uses the same half-open rule as
the availability search, so back-to-back bookings are allowed. It holds under concurrent
requests: of several simultaneous bookings for one slot, exactly one gets 201 and the rest 409
(ADR-0011).

With those three codes the 409 also says what would do instead (ADR-0042):

```json
{
  "status": 409,
  "code": "reservation-overlaps",
  "detail": "Board Room is already reserved for part of that time.",
  "suggestions": {
    "times": [
      { "start": "2026-10-05T09:00:00Z", "end": "2026-10-05T10:00:00Z" },
      { "start": "2026-10-05T11:30:00Z", "end": "2026-10-05T12:30:00Z" }
    ],
    "resources": [
      { "id": "…", "name": "Meeting Room A", "capacity": 8, "location": "2nd Floor" }
    ]
  }
}
```

- `times`: up to 3 times as long as the one asked for on the same resource, the nearest to it
  within a day either side: one in each free stretch, as near as it allows, on the quarter hour,
  never in the past nor beyond 180 days. Earliest first. Empty for `resource-unavailable`.
- `resources`: up to 4 others of the same type the caller may book, `Active` and free for the
  whole time asked for, holding the owner and everyone invited. Those at least as big as the one
  asked for come first, the smallest first; then the smaller ones, the biggest first.

Worked out once the request has failed, from what's committed then, so like the availability
search it holds nothing. An update that clashes gets the same, without the booking's own slot
counting as taken; one under way, which can only run longer, gets both lists empty.

**Cancel - errors:** 403 if the caller is neither the owner nor an Admin; 404 if the
reservation doesn't exist; 409 if it has already ended.

**Update - rules and errors.** The owner never changes, even when an Admin edits.

| State of the reservation | What can change |
|---|---|
| upcoming (not started) | anything - resource, start, end, note. A new start follows the create rules (not in the past, with the 5-minute grace, and at most 180 days ahead → 400 otherwise) |
| in progress (started, not ended) | only `endDateTime` (must stay in the future) and `note`; changing the start or the resource → 409 |
| ended, or cancelled | nothing → 409 |

When the resource or the times change, the new slot goes through the same checks as a new
booking: the resource must exist (404) and be `Active` (409), and it must not overlap another
`Confirmed` reservation (409, with `suggestions` as for create). The reservation's own current slot doesn't count, so shifting
10:00-11:00 to 10:30-11:30 works. A change to the note alone skips those checks, and so does
shortening on the same resource (a new start and end within the current ones), which claims
nothing new. So after the resource went into maintenance, a note can still be edited and a
booking can still be shortened or ended early. Other errors: 400 for the
same shape rules as create, 403 for someone who is neither the owner nor an Admin, 404 for an
unknown reservation. A PUT that changes nothing returns 200 and sends no event.

## Running over (ADR-0033)

Ten minutes before a booking under way ends, its owner gets `ReservationEndingSoon` (see
Real-time) and the app asks whether they need longer.

- **How much longer.** `GET /api/reservations/{id}/extension` lists the options, 15, 30 and 60
  minutes, that end before the resource's next `Confirmed` booking or blocked window, and within
  its kind's rules: no longer than its longest booking, and not past closing time for a kind
  booked within office hours (ADR-0046). Empty for a resource that isn't `Active`, or that the
  caller may no longer use. It's a snapshot.
- **Extending.** `POST /api/reservations/{id}/extend` moves only the end, under the same locks
  and checks as moving a booking: the extra time must be free, not blocked, and the resource
  `Active`. The check-in, the reminder and the answers to the invitation stay. Everyone invited
  gets a `MeetingExtended` message, and screens get `ReservationUpdated`.

**Running over - errors**

| Status | When |
|---|---|
| 400 | `minutes` isn't 15, 30 or 60 (`"Extend by one of these: 15, 30, 60 minutes."`) |
| 403 | neither the owner nor an Admin |
| 404 | the reservation doesn't exist |
| 409 | it's cancelled or over; the extra time is taken (`code: "reservation-overlaps"`, `"Board Room is reserved right after, so this can't run 30 minutes longer."`), blocked (`code: "resource-blocked"`), or the resource isn't `Active` (`code: "resource-unavailable"`); its kind's rules don't allow it that long (`"Desk bookings must be within office hours: Mon-Fri 09:00-18:00."`) |

## Series (ADR-0035)

A booking that repeats: one rule, and one ordinary reservation a date, each with the series'
rule as `series`. Each date can be moved, extended, checked in or cancelled like any booking.

```json
"recurrence": {
  "frequency": "Weekly",          // "Daily" | "Weekly"
  "interval": 1,                  // every 1 to 4 days or weeks
  "daysOfWeek": ["Monday"],       // a weekly one's days; it has to include the day it starts on,
                                  // and is that day alone when left out. Ignored for a daily one
  "until": "2026-11-30",          // the last day it may come back on, inclusive
  "timeZone": "Europe/Istanbul"   // IANA; the dates keep the first one's local time in it
}
```

- **The dates.** The first is the booking asked for; the others keep its local time of day and
  its length. Weeks count from Monday: every 2 weeks is the first date's week, the one two weeks
  later, and so on. A time the clocks skip moves to the first minute after it.
- **Limits.** The first date follows the rules of any booking. The last may start at most 180
  days ahead, and no further than its kind allows. At least two dates, none running into the next.
- **Its kind's rules** (ADR-0046). A date outside office hours, for a kind booked within them
  only, is skipped like one that isn't free (`code: "outside-office-hours"`, `"Outside office
  hours: Mon-Fri 09:00-18:00."`). The dates booked count against the per-person limit.
- **Closed days** (ADR-0071). A date on a day the office is closed, or after it closes early, is
  skipped the same way for any kind (`code: "office-closed"`, `"The office is closed that day:
  Republic Day."`).
- **Booking.** All the dates in one transaction, under the resource's lock. A date that's
  blocked or taken stops the lot (409 `series-conflicts`), unless `skipConflicts: true`, which
  books the others and lists the rest under `skipped`. With none free it's 409 either way.
- **Invitations.** Everyone on `attendeeIds` is invited to every date and gets one
  `SeriesInvitation`. One answer with `following` covers the rest of the series
  (`SeriesAccepted` / `SeriesDeclined` to the organizer); cancelling the rest sends one
  `SeriesCancelled`.

```json
{
  "series": { "id": "…", "frequency": "Weekly", "interval": 1, "daysOfWeek": ["Monday"],
              "until": "2026-11-30", "timeZone": "Europe/Istanbul" },
  "booked": [ /* reservations, earliest first */ ],
  "skipped": [
    { "startDateTime": "2026-10-19T07:00:00Z", "endDateTime": "2026-10-19T08:00:00Z", "free": false,
      "code": "reservation-overlaps", "reason": "Board Room is already reserved for part of that time." }
  ]
}
```

**Series - errors**

| Status | When |
|---|---|
| 400 | the first date breaks a booking's rules (`StartDateTime`, `EndDateTime`, ...); `Recurrence.Interval` isn't 1 to 4, or the dates would run into each other (`"Each date would run into the next: make it shorter, or repeat it less often."`); `Recurrence.DaysOfWeek` leaves out the day it starts on (`"The series has to include the day it starts on (Monday)."`); `Recurrence.Until` is before the first date, gives a single date (`"That's only one date: pick a later end, or more days, for it to repeat."`) or goes past 180 days, or further than the kind allows; `Recurrence.TimeZone` is unknown |
| 404 | the resource doesn't exist, or belongs to other teams |
| 409 | the resource isn't `Active` (`code: "resource-unavailable"`); dates aren't free (`code: "series-conflicts"`, `"1 of the 4 dates aren't free in Board Room. Look at the dates again, then book the others or choose another time."`), or none is; the caller would have more bookings of the kind than allowed (`code: "booking-limit"`) |

## Meetings (ADR-0032)

A booking can invite people. The organizer is the booking's owner; everyone invited gets a
message in their inbox and answers it.

- **Who may invite.** A Manager their own team's active members, an Admin any active account,
  an Employee nobody (`GET /api/reservations/invitees` lists them). Each person added must be
  able to use the resource (ADR-0022), and the room's `capacity` must hold everyone, the
  organizer included. At most 50 people. The organizer is never on their own list, and nobody
  is on it twice.
- **Changing the list.** `attendeeIds` on create and update is the whole list. Whoever is added
  is invited; whoever is taken off is told; someone already on it stays even after leaving the
  team. A new time or room tells everyone still invited and asks them to answer again (a new
  start or another room; a longer meeting keeps the answers). Changing only the note tells
  nobody. Cancelling, or a release, tells everyone.
- **Answers.** `POST /api/reservations/{id}/response`, by someone on the list, while the meeting
  is `Confirmed` and not over. `Declined` needs a `reason`. The organizer gets a message with
  the answer, and the reason; every screen showing the meeting gets it as `ReservationUpdated`.
  The same answer again changes nothing and tells nobody. A reason is never part of a
  reservation: only the organizer's message has it.
- **Check-in.** Anyone invited may check the meeting in (ADR-0030): whoever is first keeps the
  room for everyone.

**Meetings - errors**

| Status | When |
|---|---|
| 400 | on create or update: an Employee adds someone (`"Only team managers and administrators can invite people."`), someone added isn't one the caller may invite, can't use the resource (`"Mehmet Demir can't use Board Room: it belongs to another team."`), the room is too small (`"Board Room has room for 6; with you, 8 people would come."`), more than 50 people. On an update to another resource, everyone the booking keeps must be able to use it, not only the caller, who may be an Admin moving someone else's (ADR-0022): someone kept on the list who can't (the same message, under `AttendeeIds`), or the owner (under `ResourceId`). On an answer: `response` isn't `Accepted` or `Declined`, or declining without a `reason` (`"Say why you can't come."`). All under `AttendeeIds`, `ResourceId`, `Response` or `Reason` |
| 403 | answering a meeting the caller isn't invited to (`"You're not on this meeting's list."`) |
| 404 | the meeting doesn't exist |
| 409 | answering a meeting that was cancelled, or is over |

## Inbox (ADR-0032)

The signed-in user's own messages; nobody sees anyone else's.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/inbox` | any authenticated user | `GetInboxQuery` | the newest 100 messages, read or not, newest first |
| GET | `/api/inbox/unread-count` | any authenticated user | `GetUnreadInboxCountQuery` | `{ unread }`, for the badge |
| POST | `/api/inbox/{id}/read` | the recipient | `MarkInboxMessageReadCommand` | → 204; again changes nothing; someone else's message is 404 |
| POST | `/api/inbox/read-all` | any authenticated user | `MarkAllInboxMessagesReadCommand` | → 204 |

```json
{
  "id": "…", "recipientId": "…",
  "kind": "MeetingInvitation",   // MeetingInvitation | MeetingChanged | MeetingCancelled | MeetingUninvited
                                 // | MeetingExtended (ADR-0033)
                                 // | MeetingAccepted | MeetingDeclined (the last two to the organizer)
                                 // | SeriesInvitation | SeriesCancelled | SeriesAccepted | SeriesDeclined
                                 //   (ADR-0035: one message for the dates of a series)
                                 // | IssueResolved (ADR-0037: to whoever reported a problem, once
                                 //   it's fixed; the times are when it was reported and resolved,
                                 //   the note what they wrote)
                                 // | CancelledByBlock (ADR-0038: to the owner and those invited,
                                 //   the reason is the block's)
                                 // | MovedByBlock (ADR-0070: the same people, when the booking
                                 //   moved to a place like it instead; resourceName is where it
                                 //   is now, formerResourceName where it was)
                                 // | WaitlistBooked (ADR-0043: to someone waiting, the time freed
                                 //   up and is booked for them; the times are the booking's)
                                 // | ApprovalRequested (ADR-0049: to every Admin, from whoever asked)
                                 // | BookingApproved | BookingDeclined (to whoever asked, from the
                                 //   Admin; the reason is why it was declined) | ApprovalLapsed
                                 //   (to whoever asked: nobody approved it before its start)
                                 // | VisitorArrived (ADR-0069: to a visitor's host, from nobody
                                 //   when the visitor said so, from the Admin who let them in;
                                 //   resourceName is the visitor's name, note their company,
                                 //   both times when they arrived)
                                 // | CancelledByClosedDay | ShortenedByClosedDay (ADR-0071: to
                                 //   the owner and those invited, the office was closed for a
                                 //   day the booking runs into; the reason is the day's name,
                                 //   the times the booking's - for a shortened one, its new end)
  "reservationId": "…",          // null once the booking is gone
  "senderId": "…", "senderName": "Zeynep Kaya",  // both null for a release, a WaitlistBooked or
                                 // an ApprovalLapsed, which nobody sent
  "resourceName": "Board Room",  // the meeting as it was when the message was sent
  "startDateTime": "2026-10-05T10:00:00Z", "endDateTime": "2026-10-05T11:00:00Z",
  "note": "Sprint planning",
  "reason": null,                // why someone can't come, in a MeetingDeclined or SeriesDeclined;
                                 // the block's reason in a CancelledByBlock or MovedByBlock; the
                                 // closed day's name in a CancelledByClosedDay or
                                 // ShortenedByClosedDay; why an Admin declined, in a BookingDeclined
  "formerResourceName": null,    // for a MovedByBlock message: where the booking was
  "series": null,                // for a Series* message: the rule; the times are then its first
                                 // date the message covers ("from Mon 5 Oct, every Monday ...")
  "issueCategory": null,         // for an IssueResolved message: what the problem was
  "createdAt": "2026-10-01T09:00:00Z",
  "readAt": null                 // null while unread
}
```

The app writes the sentence from `kind`, in the reader's language.

## Approvals (ADR-0049)

A kind of resource can ask for an Admin's approval (`requiresApproval`, see Booking rules): a
company car, say. A booking of it that anyone but an Admin makes - `POST /api/reservations` as
usual - comes back `201` with `status: "Pending"`: asked for, not booked yet. It holds its time
as a booking does, so nobody else can take it meanwhile, and every active Admin's inbox gets an
`ApprovalRequested` message. While it waits there's no reminder, no check-in and no report; an
Admin approves it - then it's `Confirmed` - or declines it, saying why, and its owner's inbox
says so. A request still waiting at its start lapses: `Cancelled`, with `decidedAt` and no
`decidedBy`, and its owner is told.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/approvals` | Admin | `GetApprovalRequestsQuery` | what waits for approval, every resource, the soonest start first |
| POST | `/api/approvals/{id}/approve` | Admin | `ApproveReservationCommand` | → 200 with the booking, `Confirmed`; its owner gets `BookingApproved` |
| POST | `/api/approvals/{id}/decline` | Admin | `DeclineReservationCommand` | body `{ reason }`, required, at most 500 chars → 200 with the booking, `Cancelled`, its time free again; its owner gets `BookingDeclined` with the reason, and anyone invited `MeetingCancelled` |

- **Asking again.** An owner who moves a booking of such a kind to another time to come, or
  another resource of it, asks again: `Pending`, with a new `requestedAt`, approved or not, and
  the Admins are told. Shortening it, changing only its note, reminder or invitees, an Admin's
  move, and running on once it's under way leave it as it is. Moved to a kind that doesn't ask,
  it's simply booked.
- **What a request can't have.** It can't start right away, as an Admin needs the time (400 on
  `StartDateTime`, `"Company Car bookings wait for an Admin's approval, so they can't start right
  away: ask for a later time."`); nor repeat (400 on `ResourceId` for a series and its preview);
  nor a waiting list (409 `approval-required`); nor run longer or end early while it waits (409
  `awaiting-approval`). It can be changed or cancelled like any booking.
- It counts towards the kind's `maxActivePerUser`. Approving or declining what isn't waiting -
  approved, declined, cancelled, never asked - is 409 `not-awaiting-approval`; approving one whose
  start has come, 409 `approval-lapsed`. Declining needs a reason (400).
- The usage report counts only what was booked: a request declined, lapsed or withdrawn is
  neither a reservation nor a cancellation there.

## Waiting list (ADR-0043)

Someone can wait for a resource at a time that's taken. When that time frees up - the booking
in it cancelled, released for want of a check-in, ended early, shortened or moved, or a block
lifted - it's booked for whoever joined first, if they may still use the resource, and their
inbox gets a `WaitlistBooked` message. Their entry goes then.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/waitlist` | any authenticated user | `GetMyWaitlistQuery` | the caller's entries whose time hasn't ended, soonest first |
| POST | `/api/waitlist` | any authenticated user | `JoinWaitlistCommand` | body `{ resourceId, startDateTime, endDateTime }` → 201 with the entry |
| DELETE | `/api/waitlist/{id}` | the one waiting | `LeaveWaitlistCommand` | → 204; anyone else's entry is 404 |

```json
{
  "id": "…", "resourceId": "…", "resourceName": "Board Room", "resourceLocation": "5th Floor",
  "startDateTime": "2026-10-05T10:00:00Z", "endDateTime": "2026-10-05T11:00:00Z",
  "createdAt": "2026-10-01T09:00:00Z",
  "position": 1                  // 1 when nobody waiting for any of the same time joined earlier
}
```

- The times follow the create rules, the kind's own included (400 otherwise), and the resource
  must be the caller's to book (404) and `Active` (409 `resource-unavailable`). Someone with
  as many bookings of the kind as its rules allow can't join (409 `booking-limit`).
- 409 when the time is free (`code: "waitlist-slot-free"`: book it instead), when the caller
  is already waiting for that resource at part of it (`code: "waitlist-already-waiting"`), when
  they booked part of it themselves, or when they already wait for 10 times.
- A time freed after it has begun is booked from the current minute, if at least 15 minutes
  of it are left; otherwise the entry goes. The booking asks for a check-in when the resource
  does, and has a 15-minute reminder when it starts later than that.
- Entries are offered in the order people joined, so ones for times that don't overlap can all
  be booked from one freed time; one still partly taken waits on, and so does someone the
  kind's rules no longer allow: the limit reached, or the rules changed (ADR-0046). The booking is a normal one:
  calendars hear of it live, and cancelling it offers the time to the next in line.

## Calendar (ADR-0048)

Bookings in a calendar app: one at a time as an `.ics` file
(`GET /api/reservations/{id}/calendar`), or all of them through a personal link that Outlook,
Google Calendar or a phone's calendar subscribes to and fetches again by itself.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/calendar/subscription` | any authenticated user | `GetCalendarSubscriptionQuery` | the caller's link as `{ url: null, createdAt, lastFetchedAt }` - never the link itself, as only its hash is kept; 204 when they have none |
| POST | `/api/calendar/subscription` | any authenticated user | `CreateCalendarSubscriptionCommand` | → 200 with `{ url, createdAt, lastFetchedAt: null }`, the only answer with the link. Replaces the caller's old link, which stops working at once |
| DELETE | `/api/calendar/subscription` | any authenticated user | `DeleteCalendarSubscriptionCommand` | → 204; the link stops working. Nothing to do when there's none |
| GET | `/api/calendar/feed.ics?token=…` | anonymous, the link's token | `GetCalendarFeedQuery`, then `ICalendarWriter` | the feed: `text/calendar; charset=utf-8`, `Cache-Control: private, no-store`. 404 for a token that isn't a link's, or a link whose account is disabled. 429 after 120 a minute from one address (`RateLimiting:CalendarFeedPermitsPerMinute`) |

- The link is `App:FrontendUrl` + `/api/calendar/feed.ics?token=` + 64 hex digits: the app's
  own address, which passes `/api` on, as for every other call. The token is in the query
  string, which the container's web server leaves out of its log (ADR-0031). A calendar on the
  internet - Google Calendar, Outlook on the web - fetches it from its own servers, so it needs
  the app on the internet too.
- The feed has the owner's bookings and the meetings they're invited to and haven't declined,
  from 90 days ago on, each `Confirmed`; an unanswered invitation is `TENTATIVE`. What's
  cancelled is left out, so it goes from the calendar at its next fetch. It's in the owner's
  saved language (ADR-0023), whatever the calendar app asks in, and asks to be fetched again
  every hour (`REFRESH-INTERVAL`, and `X-PUBLISHED-TTL` for Outlook). Each fetch is noted as
  `lastFetchedAt`.
- Each booking is an event with the same `UID` wherever it's written,
  `{reservationId}@smartdesk`, so a calendar app updates its copy when the booking moves.
  Times are UTC. Title: the resource; location: where it is; description: who invited the
  reader and what they answered, who else is invited, the note, the check-in rule, and a link
  to the booking in the app (also its `URL`). A cancelled booking downloaded as a file comes
  as `CANCELLED`, and so does a meeting the reader declined.

## Notifications (ADR-0056)

Notifications on the user's phones and browsers, through each device's own push service (Web
Push). Off until the API has its VAPID keys.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/push` | any authenticated user | `GetPushStatusQuery` | `{ enabled, publicKey }`: whether the server sends them, and the key a browser subscribes with (`applicationServerKey`), null while off |
| PUT | `/api/push/subscription` | any authenticated user | `SavePushSubscriptionCommand` | body `{ endpoint, p256dh, auth }`, the address and keys of the browser's `PushSubscription` → 204. The same device again refreshes it; a device someone else had is the caller's now; past 10 devices the caller's one seen longest ago goes. 400 for an address that isn't Apple's, Google's, Microsoft's or Mozilla's push service over https, or keys that aren't a P-256 point and a 16-byte secret. 503 while off |
| DELETE | `/api/push/subscription` | any authenticated user | `DeletePushSubscriptionCommand` | body `{ endpoint }` → 204, also when the device isn't the caller's or isn't there |
| POST | `/api/push/test` | any authenticated user | `SendTestPushCommand` | → 202 `{ devices }`: a notification to each of the caller's devices; with none, nothing is sent. 503 while off; 429 after 5 a minute (`RateLimiting:PushTestPermitsPerMinute`) |

- What's sent: the reminder, the warning before a release, the release and the question before a
  booking ends, to whom they reach live (see Real-time), and every new inbox message, and each
  working morning's summary (ADR-0072). In the recipient's saved language, with the times in the
  office's zone, worded as the inbox words them. Switched-off accounts get none, and nobody gets
  a kind they turned off or one that falls in their quiet hours (see Notification choices).
- The payload is what Angular's service worker shows: `{ notification: { title, body, icon, tag,
  data: { onActionClick: { default: { operation: "navigateLastFocusedOrOpen", url } } } } }`.
  Tapping it opens `/reservations/mine`, `/inbox`, `/admin/approvals`, `/visitors`,
  `/dashboard` or `/profile`. Beside it, `badge`: the recipient's unread messages as it's sent, its own among
  them, which SmartDesk's worker puts on the installed app's icon (ADR-0058).
- Each is encrypted for its device (RFC 8291, `Content-Encoding: aes128gcm`) and carries a VAPID
  token (RFC 8292, `Authorization: vapid t=…, k=…`, valid 12 hours), a `TTL` - 15 minutes for the
  booking notices, an hour for a release, three hours for the morning summary, a day for a
  message - and an `Urgency`. A device its
  push service answers 404 or 410 for is forgotten.

### Notification choices (ADR-0072)

Which kinds come to the caller's devices, and the hours none does. Kept per account, so the
same on every device; someone who never chose gets every kind, at any hour.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/notification-preferences` | any authenticated user | `GetNotificationPreferencesQuery` | the caller's choices, below |
| PUT | `/api/notification-preferences` | any authenticated user | `SaveNotificationPreferencesCommand` | body `{ morningSummary, reminders, meetings, bookings, visitors, announcements, quietFrom, quietUntil }` → 200 with the choices. 400 for quiet hours with one end, off the quarter hour, or starting when they end |

```jsonc
{
  "morningSummary": true,   // each working day's summary
  "reminders": true,        // before a booking starts, its release warning, the release, before it ends
  "meetings": false,        // invitations, a meeting's or series' changes, the answers (inbox kinds Meeting*, Series*)
  "bookings": true,         // the rest of the inbox: approvals, cancellations, moves, the waiting list...
  "visitors": true,         // a visitor of the caller's has arrived
  "announcements": true,
  "quietFrom": "22:00:00",  // both or neither, on the office's clock; may run past midnight
  "quietUntil": "07:00:00", // the end isn't quiet: 07:00 sends
  "summaryAt": "08:30:00",  // when the summary comes (MorningSummary:At), to say so
  "timeZone": "Europe/Istanbul"
}
```

- Notices about the account - a sign-in on a new device (ADR-0062), the test - aren't in any
  kind: they always come, quiet hours or not.
- A notice turned off or in quiet hours isn't sent later: it's dropped for push only, and the
  inbox has its message as ever.
- **The morning summary.** Each day the office is open (`OfficeHours.Workdays`, not a closed day,
  ADR-0071), from `MorningSummary:At` on its clock (`08:30`, between `05:00` and `12:00`) and up
  to three hours after it, one notification to each person with a device who has a confirmed
  booking that day that hasn't ended, theirs or one they said they'd come to, or a visitor expected:
  `Today at the office` - "09:00–17:00 Desk 5-02 · 10:00–11:00 Meeting Room B · Your team in the
  office: 4 · Visitors you're expecting: 1", three bookings at most and "+N more", and on a day
  the office closes early, when. Team as Who's in counts it (ADR-0063). Tag `morning-summary`.
  Sent once a day, whichever server gets there first (`MorningSummaryDays`).

## Lobby screens (ADR-0064)

A screen in the office - a TV in the lobby - showing its meeting rooms, its free desks and how many
people are in, with nobody signed in on it. Admins set them up; each proves itself with a token
of its own, given out once in its link (`/lobby#<token>`, after `#`, so it reaches no server's
log) and kept only as its SHA-256.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/lobby-screens` | Admin | `GetLobbyScreensQuery` | → `[{ id, name, location, createdAt, lastSeenAt }]` by name. `location`: the floor it shows, null for the whole office. `lastSeenAt`: when it last asked, noted once a minute at most; null until it's opened |
| POST | `/api/lobby-screens` | Admin | `CreateLobbyScreenCommand` | body `{ name, location? }` → 201 `{ screen, link }`, `Cache-Control: no-store`: the link is shown this once. 400: `name` missing, over 60 characters or not on one line; `location` a floor no resource is on. 409 `lobby-screens-full` with 20 set up already |
| DELETE | `/api/lobby-screens/{id}` | Admin | `DeleteLobbyScreenCommand` | → 204: its link stops working, and the screen says so on its next ask. 404 for none |
| GET | `/api/lobby?timeZone=Europe/Istanbul` | none (the screen's token in `X-Lobby-Token`) | `GetLobbyQuery` | → what the screen shows (below). 404, as for no screen at all, when the token isn't one's. Limited by address: `RateLimiting:LobbyScreenPermitsPerMinute`, 120 by default; a screen asks every 30 seconds |

```json
{
  "screenName": "Entrance",
  "location": null,                       // its floor, or null for the whole office
  "now": "2026-11-26T08:36:00Z",          // the server's clock
  "appUrl": "https://smartdesk.example/", // for the QR code that opens SmartDesk on a phone
  "peopleToday": 17,                      // in today across the office, whatever its floor (ADR-0063)
  "rooms": [                              // meeting rooms in use or in maintenance, by floor and name
    {
      "id": "…", "name": "Board Room", "location": "5th Floor", "capacity": 16, "status": "Active",
      "bookings": [ /* the rest of today, as a door screen's: times only, at most 6 */ ],
      "blocks": [ /* today's blocked windows still to come or under way */ ]
    }
  ],
  "desks": [ { "location": "3rd Floor", "free": 4, "total": 6 } ],  // active desks, free right now
  "announcements": [                      // showing now, newest first, at most 3 (ADR-0065)
    { "id": "…", "title": "Breakfast on Friday", "body": "Croissants on the 5th floor.", "tone": "Good" }
  ],
  "welcomes": [                           // visitors who've just arrived, newest first, at most 3
    { "id": "…", "visitorName": "Deniz", "hostName": "Ayşe" }   // first names only (ADR-0069)
  ]
}
```

No names anywhere: a lobby is no place for them, as a corridor isn't (ADR-0034). An
announcement comes without its author for the same reason. The one exception is a visitor whose
host asked for them to be welcomed (ADR-0069): for ten minutes after they arrive, until they
leave, their first name and their host's, which is what a receptionist would say aloud.
`hostName` is null once the host's account is gone.

## Announcements (ADR-0065)

News for the whole office from its Admins: at the top of everyone's dashboard and on the lobby
screens, from when it's posted until `endsAt`, and to the phones with notifications on when its
Admin asks.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/announcements` | any signed-in user | `GetCurrentAnnouncementsQuery` | → the ones showing now, newest first, at most 5 |
| GET | `/api/announcements/all` | Admin | `GetAllAnnouncementsQuery` | → every one, the ones that ended too, newest first, the last 100 |
| POST | `/api/announcements` | Admin | `CreateAnnouncementCommand` | body `{ title, body?, tone, endsAt, notify }` → 201 with it. 400: `title` missing, over 100 characters or not on one line; `body` over 1000 characters, or with control characters other than line breaks and tabs; `tone` none of `Info`, `Good`, `Warning`; `endsAt` not later than now, or more than 60 days on. `notify: true` also sends it to every device with notifications on (ADR-0056) but its author's: "Announcement: Breakfast on Friday" with its first words, opening `/dashboard` |
| DELETE | `/api/announcements/{id}` | Admin | `DeleteAnnouncementCommand` | → 204: it goes from every dashboard and lobby screen on their next ask. 404 for none |

```json
{
  "id": "…",
  "title": "Breakfast on Friday",
  "body": "Croissants on the 5th floor.\nFrom 9:00.",  // its lines kept; null for a title alone
  "tone": "Good",                          // Info, Good or Warning
  "createdAt": "2026-11-27T07:00:00Z",     // when it was posted, and started showing
  "endsAt": "2026-12-04T21:00:00Z",        // when it stops: the app sends the end of a last day
  "authorId": "…",
  "authorName": "Zeynep Kaya"              // null once the account is gone
}
```

## Visitors (ADR-0069)

Someone coming to see a person in the office: registered by their host, who sends them their
invitation link. The visitor opens it on their phone with no account and says they're here, and
the host is told at once. Each visit proves itself with a token of its own, given out once in
its link (`/visit/<id>#<token>`, after `#`, so it reaches no server's log) and kept only as its
SHA-256.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/visits/mine` | any authenticated user | `GetMyVisitsQuery` | → the caller's own visits still kept, those to come and the past month's, latest first, the latest 200 |
| GET | `/api/visits?date=2026-12-09&timeZone=Europe/Istanbul` | Admin | `GetVisitsOnDayQuery` | → everyone's visits expected that local day, by time, with `hostName`: for reception. `date` omitted → today in `timeZone`; `timeZone` omitted → UTC, unknown → 400; a date outside the years 2000-2100 → 400 |
| POST | `/api/visits` | any authenticated user | `CreateVisitCommand` | body `{ visitorName, visitorCompany?, expectedAt, note?, welcomeOnLobby }` → 201 `{ visit, link }`, `Cache-Control: no-store`: the link is shown this once. 400: `visitorName` missing, over 100 characters or not on one line; `visitorCompany` over 100 or not on one line; `note` over 500, or with control characters other than line breaks and tabs; `expectedAt` more than an hour ago, or more than 90 days on. 409 `visits-full` with 50 of the caller's still to come |
| POST | `/api/visits/{id}/link` | the host, or an Admin | `NewVisitLinkCommand` | → `{ visit, link }`, `Cache-Control: no-store`: a new token, and the old link stops working. 403 for someone else's, 404 for none |
| POST | `/api/visits/{id}/arrived` | the host, or an Admin | `RecordVisitStepCommand` | → the visit, arrived now, at any time. The first arrival tells the host (below), unless the host said so; again changes nothing. 403, 404 as above |
| POST | `/api/visits/{id}/left` | the host, or an Admin | `RecordVisitStepCommand` | → the visit, left now; again changes nothing. 409 `visit-not-arrived` before it arrived |
| DELETE | `/api/visits/{id}` | the host, or an Admin | `CancelVisitCommand` | → 204: called off, and its link stops working. 409 `visit-arrived` once the visitor is there |
| GET | `/api/visits/{id}/invitation` | none (the link's token in `X-Visit-Token`) | `GetInvitationQuery` | → what the visitor sees (below). 404, as for no visit at all, when the token isn't the visit's. Limited by address: `RateLimiting:VisitInvitationPermitsPerMinute`, 120 by default |
| POST | `/api/visits/{id}/invitation/arrived` | as above | `RecordInvitationStepCommand` | → the invitation, arrived now: the visitor says they're here. Only from `arrivalOpensAt` until `arrivalClosesAt`, else 409 `visit-closed`; again changes nothing |
| POST | `/api/visits/{id}/invitation/left` | as above | `RecordInvitationStepCommand` | → the invitation, left now; again changes nothing. 409 `visit-not-arrived` before it arrived |

```json
// A visit, to its host and reception
{
  "id": "…", "hostId": "…",
  "hostName": "Ayşe Yılmaz",               // on reception's list only; null otherwise
  "visitorName": "Deniz Kaya", "visitorCompany": "Acme",   // company null when not given
  "expectedAt": "2026-12-09T07:30:00Z",
  "note": "Ask for me at the front desk.", // for the visitor, on their invitation; its lines kept
  "welcomeOnLobby": true,                  // the lobby screens greet them when they arrive
  "createdAt": "2026-12-08T15:00:00Z",
  "arrivedAt": null, "leftAt": null        // when they arrived and left; null until then
}

// What the visitor's link shows them
{
  "visitorName": "Deniz Kaya", "visitorCompany": "Acme",
  "hostName": "Ayşe Yılmaz",               // null once the host's account is gone
  "expectedAt": "2026-12-09T07:30:00Z",
  "note": "Ask for me at the front desk.",
  "now": "2026-12-09T07:21:00Z",           // the server's clock
  "arrivalOpensAt": "2026-12-09T05:30:00Z",  // two hours before their time
  "arrivalClosesAt": "2026-12-09T19:30:00Z", // twelve hours after it
  "arrivedAt": null, "leftAt": null
}
```

- The first arrival, however it's said, puts a `VisitorArrived` message in the host's inbox
  (see Inbox), sent live and to their devices (ADR-0056): "Your visitor is here", "Deniz Kaya
  (Acme), 10:21", opening `/visitors`. From nobody when the visitor said so; from the Admin who
  let them in; none when the host said so themselves.
- With `welcomeOnLobby`, the lobby screens greet the visitor for ten minutes after they arrive,
  until they leave, by first name, with their host's (see Lobby screens).
- Visits are deleted 30 days after `expectedAt`, the visitor's name with them, every hour
  (`Visits:IntervalSeconds`, 3600 by default). The history (ADR-0052) doesn't keep them.

## Check-in (ADR-0030)

A resource with `checkInRequired` has a QR code at its door. Whoever booked it scans the code,
which opens `/check-in/{id}?code=…` in the app, and checks in there
(`POST /api/resources/{id}/check-in`).

- **The window.** From 10 minutes before the start until its grace after - 15 minutes, or
  `CheckIn:GraceMinutes`, from 1 to 60 (ADR-0040) - and never once the booking is over. The owner
  checks in, or anyone invited to it (ADR-0032), and only a `Confirmed` booking.
- **Release.** A booking nobody checked in to by then is released: its `status` becomes
  `Cancelled` and `releasedAt` is set. A background job looks every 30 seconds
  (`CheckIn:IntervalSeconds`; `CheckIn:Enabled: false` switches releasing off), so a release
  can be up to one interval late, never early. A booking that's already over is left alone.
- **Who needs a check-in.** A booking needs one when its resource asked for it when it was booked
  (or last moved to a new start or another resource) and still does. That's the `checkInRequired`
  a reservation carries.
  - Staying longer, or ending early, keeps it: a meeting that runs over isn't released for a
    check-in nobody asked of it when it was booked.
  - Switching check-in on doesn't catch bookings made without knowing.
  - Switching it off stops every release at once.
- **Moving a booking.** A new start, or another resource, undoes the check-in: that's another
  visit. Ending early keeps it.
- **Several bookings.** When two of the caller's bookings are open at once (back to back), the
  one still waiting goes first.

**Door screen (ADR-0034).** A screen at the door shows a code that changes every 30 seconds:
an HMAC-SHA256 of the 30-second step, as 20 hex digits, keyed by the screen's own key - the
hash of its token, which nothing returns - so the printed code's secret can't compute it
(ADR-0039). While one is set up, only that code checks in, and the step before is still taken;
the printed code is refused.

| Method | Path | Auth | Query | Notes |
|---|---|---|---|---|
| GET | `/api/check-in/times` | anyone, signed in or not | `GetCheckInTimesQuery` | → 200 `{ "opensBeforeMinutes": 10, "graceMinutes": 15, "warnBeforeReleaseMinutes": 5 }`: the window's lengths, so the app says and counts with the API's own (ADR-0040). `graceMinutes` is `CheckIn:GraceMinutes`; with a grace under five minutes, `warnBeforeReleaseMinutes` is the grace: the warning comes at the start. The app reads them once, as it starts. |
| GET | `/api/door/{resourceId}?timeZone=` | the screen's token, in `X-Door-Token` (no user) | `GetDoorScreenQuery` | the room, today's bookings that aren't over (times only, at most 8), blocked windows, and the check-in link with the current code until `changesAt`; `checkIn` is null when the resource uses no check-in. "Today" is in `timeZone` (UTC when left out). A wrong or old token is the same 404 as no resource. 429 after 600 a minute from one address (`RateLimiting:DoorScreenPermitsPerMinute`): a screen asks about six times a minute, and a building's screens usually share an address. |

```json
{
  "resourceName": "Board Room", "location": "5th Floor", "capacity": 8, "status": "Active",
  "now": "2026-10-05T10:02:00Z",
  "bookings": [{ "startDateTime": "…", "endDateTime": "…", "checkInNeeded": true, "checkedIn": false }],
  "blocks": [{ "startDateTime": "…", "endDateTime": "…", "reason": "Cleaning" }],
  "checkIn": { "url": "https://…/check-in/{id}?code=0f3a…", "changesAt": "2026-10-05T10:02:30Z" }
}
```

- **The warning.** Five minutes before a booking nobody checked in to is released, its owner
  and those invited get `ReservationReleaseWarning` (see Real-time), once. With a shorter
  grace, at the start (ADR-0040).
- **Who checked in.** A reservation carries `checkedInBy` and `checkedInByName`; moving it to a
  new start or another resource clears them with `checkedInAt`.

**The page without an account (ADR-0050).** The page a QR code opens works for someone nobody is
signed in for, with the code alone: the printed one, or with a door screen set up, one of its
codes of the last half hour (checking in still takes its current one). A wrong code is the same
404 as no resource, another team's resource included.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/door/{resourceId}/visit?timeZone=` | the code, in `X-Check-In-Code` (no user) | `GetDoorVisitQuery` | what the door screen shows - the room, the rest of today's bookings (times only, at most 20), blocked windows - with `resourceTypeName`, `description`, `features` and `checkInRequired`, and the problems still open there, in `openIssues` (`id`, `category`, `description`, `isBlocking`, `status`, `createdAt`: no reporter, no photo). 429 after 300 a minute from one address (`RateLimiting:DoorPagePermitsPerMinute`). |
| POST | `/api/door/{resourceId}/check-in` | the code, in the body (no user) | `CheckInCommand`, with `AtTheDoor` | body `{ code }`: checks in the booking of the resource waiting for its check-in now, whoever's it is → 200 `{ startDateTime, endDateTime, checkInNeeded: true, checkedIn: true }`. A code that doesn't open the page is 404 before anything else; then the errors below, with `"No booking of Board Room is waiting for its check-in right now. …"` for `nothing-to-check-in`. The booking's `checkedInBy` stays null, unless someone signed in sent it. |
| POST | `/api/door/{resourceId}/issues` | the code, in the form (no user) | `CreateIssueReportCommand`, with `DoorCode` | as `POST /api/resources/{id}/issues`, with a `code` field → 201 with the report, its `reportedByUserId` and `reportedByName` null. 404 for a wrong code. |

**Check-in - errors**

| Status | When |
|---|---|
| 400 | no `code`, or longer than a code |
| 403 | the code isn't the resource's current one: printed before it was replaced (`"This QR code is no longer valid. Scan the current code for Board Room."`), or, with a door screen, not this step's or the last one's (`"This code has expired. Scan the code on the door screen of Board Room again."`) |
| 404 | the resource doesn't exist, or belongs to other teams |
| 409 | the resource doesn't use check-in (`code: "check-in-not-used"`), or none of the caller's bookings of it is open for one now (`code: "nothing-to-check-in"`, `"You have no booking of Board Room to check in to right now. Check-in opens 10 minutes before the start and closes 15 minutes after it."`) |
| 429 | more than 20 check-ins a minute from one user, or without a user, from one address (`RateLimiting:CheckInPermitsPerMinute`) |

## Problem reports (ADR-0037)

Anyone who may use a resource reports a problem with it, usually from the page its QR code
opens: the TV doesn't work, the room needs cleaning. Those who may manage the resource - the
Admins, and the Manager of the one team it belongs to - follow the reports up.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/resources/{id}/issues` | any authenticated user | `GetOpenIssuesQuery` | the problems still open on the resource (`Open` or `InProgress`), those that make it unusable first, then the newest. 404 for another team's resource. |
| POST | `/api/resources/{id}/issues` | any authenticated user | `CreateIssueReportCommand` | `multipart/form-data`: `category`, `description` (up to 500 chars), `isBlocking` (false when left out) and an optional `photo`, a JPEG, PNG or WebP of at most 2 MB, as for a resource's photo → 201 with the report. 429 after 10 a minute from one user (`RateLimiting:IssueReportPermitsPerMinute`). |
| GET | `/api/issues?status=&resourceId=` | Admin or Manager | `GetIssueReportsQuery` | every report for an Admin; for a Manager, those on resources that belong to their team alone. Unresolved first, the blocking ones first among those, then the newest. |
| PATCH | `/api/issues/{id}` | Admin or Manager | `UpdateIssueStatusCommand` | body `{ status }`: `Open` and `InProgress` back and forth, then `Resolved`, which is final; resolving again changes nothing. Resolving sends the reporter an `IssueResolved` inbox message, unless they resolved it themselves or reported it without an account (ADR-0050). Only those who may manage the resource. |
| GET | `/api/issues/{id}/photo` | any authenticated user | `GetIssuePhotoQuery` | the image, for anyone who may use the resource, with `Cache-Control: private, max-age=86400` (a report's photo never changes) and `X-Content-Type-Options: nosniff`; 404 when there's none |

```json
{
  "id": "…", "resourceId": "…", "resourceName": "Board Room",
  "category": "Display",         // Display | Projector | AudioVideo | AirConditioning | Cleaning
                                 // | Furniture | Other
  "description": "The TV doesn't turn on",
  "isBlocking": true,            // the resource can't be used until it's fixed
  "status": "Open",              // Open | InProgress | Resolved
  "hasPhoto": true,
  "reportedByUserId": "…", "reportedByName": "Ayşe Yılmaz",   // both null when reported at the
                                 // door without an account (ADR-0050)
  "createdAt": "2026-10-08T10:00:00Z",
  "resolvedAt": null
}
```

- **One report per problem.** While a report of a category is still open on a resource, another
  of the same category is refused: 409, `code: "issue-already-reported"`, `"This problem with
  Board Room has already been reported and isn't fixed yet."`. `Other` is the exception, since
  two of those are rarely the same thing. Reporting takes the resource's lock (ADR-0011), so two
  people reporting at once can't both get in.
- **Resolved is final.** Moving a resolved report anywhere else is 409, `code: "issue-resolved"`.
  The problem coming back is a new report.

**Problem reports - errors**

| Status | When |
|---|---|
| 400 | no `category`, or one that isn't listed; `description` empty or over 500 chars; a `photo` over 2 MB, not a JPEG, PNG or WebP, or over 4096 pixels on a side (on `Photo`) |
| 403 | moving a report on a resource the caller may use but not manage (a shared one, for a Manager); an Employee asking for the list or moving a report |
| 404 | the resource or the report doesn't exist, or belongs to other teams |
| 409 | `issue-already-reported`, `issue-resolved` (above) |
| 429 | more than 10 reports a minute from one user |

## Resource blocks

A block takes a resource out of booking for one window - planned maintenance, an event, a
car at the service - without changing its status. Blocks use the same half-open
`[start, end)` rule as reservations.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/resource-blocks?from=&to=&resourceId=` | any authenticated user | `GetResourceBlocksQuery` | blocks overlapping `[from, to)`, earliest first; same limit as the calendar (42 days plus an hour). Drawn next to the calendar's reservations. Only blocks on resources the caller may use. |
| GET | `/api/resource-blocks/plan?resourceId=&startDateTime=&endDateTime=` | Admin or Manager | `GetClosurePlanQuery` | what blocking the resource for that window would do to its bookings (ADR-0070): each one in it, earliest first, with where it would move and the other places it could go. The same time rules and resource rules as for POST; changes nothing. |
| POST | `/api/resource-blocks` | Admin or Manager | `CreateResourceBlockCommand` | body: `{ resourceId, startDateTime, endDateTime, reason, moves, cancelReservations }` → 201. `moves` (ADR-0070, none when left out), `[{ reservationId, resourceId }]`, moves those bookings to those places with it; `cancelReservations` (false when left out, ADR-0038) cancels the rest of the window's bookings with it. A Manager may block only a resource that belongs to their team alone (403 for a shared one; 404 for another team's, ADR-0022). |
| DELETE | `/api/resource-blocks/{id}` | Admin or Manager | `DeleteResourceBlockCommand` | → 204; 404 if it doesn't exist. A Manager, as for POST. |

```json
{
  "id": "…", "resourceId": "…", "resourceName": "Meeting Room A",
  "startDateTime": "2026-10-05T10:00:00Z", "endDateTime": "2026-10-05T14:00:00Z",
  "reason": "Projector replacement",
  "createdByUserId": "…"
}
```

**Plan** (ADR-0070)

```json
{
  "bookings": [
    {
      "reservationId": "…", "userId": "…", "userDisplayName": "Zeynep Kaya",
      "startDateTime": "2026-10-05T10:00:00Z", "endDateTime": "2026-10-05T11:00:00Z",
      "status": "Confirmed",        // or Pending, waiting for approval (ADR-0049)
      "note": "Sprint planning",
      "people": 3,                  // the owner and everyone invited
      "underWay": false,            // started already: it can't move, and is cancelled
      "moveTo": "…",                // where it goes unless another option is chosen; null when
                                    // it's under way or nothing like it is free
      "options": [                  // at most 6, best first (plus moveTo, if it isn't among them)
        {
          "id": "…", "name": "Meeting Room B", "capacity": 8, "location": "2nd Floor",
          "missingFeatures": ["Projector"]   // the closed resource's features it hasn't
        }
      ]
    }
  ]
}
```

A place a booking could go: another resource of the same type, `Active`, that the caller may
book, free of other bookings and blocks for the booking's whole time, with room for everyone on
it, and one they all may use (a team's resource, only if they're all in its teams). Best first:
the fewest of the closed resource's features missing, then in the same location, then those at
least as big as the closed one, smallest first, then the smaller ones, biggest first. The dates
of a repeating booking go where its earlier dates went, when that place is free.

**Create - errors**

| Status | When |
|---|---|
| 400 | start more than 5 minutes in the past; end not after start; longer than 366 days; `reason` empty or over 200 chars; more than 2000 `moves`, a booking in them twice, or one to the resource being blocked |
| 404 | the resource doesn't exist, or a place in `moves` the caller may not use |
| 409 | another block on the resource overlaps (`code: "block-overlaps-block"`, `"Meeting Room A is already blocked for part of that time."`); bookings overlap that are neither moved nor cancelled (`code: "block-overlaps-reservations"`, `"2 confirmed reservation(s) on Meeting Room A overlap this window. Cancel or move them first."`); or a booking can't move where it was asked to any more - the place was booked or blocked since, the booking has started, or the place doesn't fit it (`code: "block-move-unavailable"`, `"A booking can't move to Meeting Room B any more: …"`). Nothing changes; the plan can be asked for again. |

Without `cancelReservations`, existing reservations are never cancelled by a block: the admin
moves them with `moves`, or cancels or moves them first with the reservation endpoints, and
then blocks. With it (ADR-0038), the reservations in the window that aren't moved, one under way
included, are cancelled in the same transaction as the block. Their owners and everyone invited
get a `CancelledByBlock` inbox message with the block's reason, and every screen hears
`ReservationCancelled`. A moved one (ADR-0070) keeps its times, people and their answers, note
and status, and takes the new place's check-in rule (one already made is undone); its people get
a `MovedByBlock` message and a push saying from where to where and why, and every screen hears
`ReservationUpdated`. Whoever blocked it is told nothing. While a block exists, booking or moving a
reservation into its window returns 409 with the block's `reason`, and availability search
leaves the resource out.

## Dashboard

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/dashboard?timeZone=Europe/Istanbul` | any authenticated user | `GetDashboardQuery` | today's reservations, resources currently in use, the caller's upcoming reservations Today's list, in-use list and the active-resource count cover only resources the caller may use; their own upcoming reservations are all theirs (ADR-0022). |
| GET | `/api/dashboard/usual-desk` | any authenticated user | `GetUsualDeskQuery` | the caller's usual desk and the next days they could book it at their usual time (ADR-0075); 204 when they have none, or no day to offer it on. |

`timeZone` is an IANA id - in the browser, `Intl.DateTimeFormat().resolvedOptions().timeZone`.
It decides what "today" means: the server runs on UTC, so without it 01:30 in Istanbul would
still count as yesterday. Omitted → UTC. Unknown id → 400.

```json
{
  "generatedAt": "2026-09-23T15:13:00Z",
  "timeZone": "Europe/Istanbul",
  "todayStart": "2026-09-22T21:00:00Z",   // local midnight, as UTC
  "todayEnd": "2026-09-23T21:00:00Z",     // next local midnight (23 or 25 h later on DST days)
  "stats": { "activeResources": 7, "resourcesInUseNow": 1, "reservationsToday": 2, "myUpcomingReservations": 1 },
  "today": [ /* every Confirmed reservation overlapping today, all resources, earliest first */ ],
  "inUseNow": [ /* Confirmed reservations running right now, ending soonest first */ ],
  "myUpcoming": [ /* the caller's next 5 Confirmed reservations that haven't started */ ]
}
```

Every list holds the reservation shape shown under Reservations. `stats.myUpcomingReservations`
is the full count, while `myUpcoming` is capped at 5.

`GET /api/dashboard/usual-desk` (ADR-0075): of the desks the caller may still use, the one they've
booked most - not cancelled, starting in the last 56 days or later - if at least twice; ties go
to the one booked most recently. Their usual time is the start and end they've booked it for
most, on the office's clock; a booking over midnight has none. The days are the next 5 the
office is open, from today and at most 28 days ahead, on which the desk kind's rules let that
time be booked (ADR-0046): not a closed day (ADR-0071), not too far ahead, within office hours
when the kind keeps to them. Today counts while 30 minutes of the usual time are still to come,
from the next quarter hour. How many bookings one person may have is left to the booking.

```json
{
  "resourceId": "…", "resourceName": "Desk 3-01", "location": "3rd Floor",
  "timesBooked": 6,                 // in the last 56 days and ahead
  "usualStart": "09:00:00",         // on the office's clock
  "usualEnd": "18:00:00",
  "reminderMinutes": 15,            // as the last booking at those times had it
  "needsApproval": false,           // a desk the caller books waits for an Admin (ADR-0049)
  "days": [                         // earliest first
    {
      "date": "2026-12-16",         // on the office's calendar
      "startDateTime": "2026-12-16T07:15:00Z",   // today: from the next quarter hour
      "endDateTime": "2026-12-16T15:00:00Z",
      "state": "Free",              // Free | Booked | Taken | Blocked | OutOfUse
      "booked": null,               // Booked: the desk the caller has then, this one or another
      "instead": null               // Taken, Blocked, OutOfUse: the best free desk then - one the
                                    // caller starred first, then one at the same location, then
                                    // by name; null when none is
    }
  ]
}
```

The dashboard books a day with `POST /api/reservations`, with its times and `reminderMinutes`.

## Who's in (ADR-0063)

Who's in the office on a day, arranged by person: everyone a confirmed booking brings in that day,
and everyone who accepted an invitation to one, with each place and time.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/whos-in?date=2026-11-27&timeZone=Europe/Istanbul` | any authenticated user | `GetWhosInQuery` | the bookings overlapping that local day: Confirmed only (not cancelled, released or waiting for approval), on resources the caller may use (ADR-0022), as on the dashboard. `date` omitted → today in `timeZone`; `timeZone` works as on the dashboard (omitted → UTC, unknown → 400). A date that isn't one, or outside the years 2000-2100 → 400. |
| GET | `/api/whos-in/teammates` | any authenticated user | `GetTeammatesQuery` | the others in the caller's team (ADR-0066), whose bookings the floor plan colours as the team's: its Manager and its Employees who can sign in, without the caller - the team `inMyTeam` marks. Empty for an Admin, an Employee outside any team, or a Manager with nobody in it. |
| GET | `/api/whos-in/week?date=2026-12-03&timeZone=Europe/Istanbul` | any authenticated user | `GetOfficeWeekQuery` | how many people are in each day, Monday to Sunday, of the week `date` falls in (ADR-0067), counted as above: the dashboard's chart. `date` omitted → this week in `timeZone`; zone and date as above (unknown zone, or a date outside 2000-2100 → 400). |

```json
{
  "date": "2026-11-27",
  "timeZone": "Europe/Istanbul",
  "hasTeam": true,                 // the caller is in a team: a Manager's own, or an Employee's
  "people": [                      // in the order of the request's language (Turkish: Işıl, İpek)
    {
      "userId": "…", "name": "Ayşe Yılmaz",
      "isMe": false,
      "inMyTeam": true,            // the caller's Manager, or an active Employee in that team
      "visits": [                  // earliest first
        {
          "reservationId": "…", "resourceId": "…", "resourceName": "Board Room",
          "resourceTypeName": "Meeting Room", "location": "5th Floor",
          "startDateTime": "2026-11-27T11:00:00Z", "endDateTime": "2026-11-27T12:00:00Z",
          "checkedIn": false,
          "invited": true,           // someone else's meeting she said she'd come to
          "organizerName": "Zeynep Kaya"  // null for her own booking, or an organizer whose account is gone
        }
      ]
    }
  ],
  "closed": null                  // the office is closed that day, or closes early (ADR-0071): a
                                   // closed day, as in Closed days
}
```

Invitees who haven't answered, or can't come, aren't listed; nor is anyone whose account is gone.

`GET /api/whos-in/teammates`:

```json
{ "userIds": ["…", "…"] }   // in order; the floor plan matches them to its bookings' userId
```

`GET /api/whos-in/week`:

```json
{
  "weekStart": "2026-11-30",        // its Monday
  "timeZone": "Europe/Istanbul",
  "hasTeam": true,
  "days": [                          // Monday to Sunday
    { "date": "2026-11-30", "workday": true, "people": 14, "fromMyTeam": 5, "meIn": true,
      "closed": null }              // as on Who's in (ADR-0071)
  ]
}
```

`fromMyTeam` counts the caller too, when they're in; it's 0 for someone in no team.

## Reports

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/reports/usage?from=2026-09-01&to=2026-09-30&timeZone=Europe/Istanbul&resourceTypeId=` | Admin | `GetUsageReportQuery` | how resources were used over whole local days, `from` and `to` both included (at most 92 days). `timeZone` works as on the dashboard (omitted → UTC, unknown → 400). `to` before `from` → 400. |
| GET | `/api/reports/usage/workbook?…` | Admin | `GetUsageReportQuery`, then `IUsageReportWorkbook` | the same report as an Excel workbook (ADR-0045): `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`, named `smartdesk-usage-2026-09-01-2026-09-30.xlsx`. Same parameters and errors. Sheets: summary, resources, types, people, by hour, in the language of `Accept-Language`; numbers stay numbers, formatted by Excel. |

```json
{
  "from": "2026-09-01", "to": "2026-09-30", "timeZone": "Europe/Istanbul",
  "fromUtc": "2026-08-31T21:00:00Z", "toUtc": "2026-09-30T21:00:00Z",
  "workingHours": "Mon-Fri 09:00-18:00",  // the office's hours (ADR-0046), in the request's language
  "opensAt": "09:00:00", "closesAt": "18:00:00",
  "workingHoursPerResource": 198,        // office hours in the range, per resource, without the
                                         // time the office is closed (ADR-0071)
  "totals": { "resources": 7, "reservations": 42, "cancelled": 5, "bookedHours": 120.5,
              "workingHoursBooked": 98, "workingHoursAvailable": 1386, "utilization": 0.0707,
              "noShows": 2, "checkedIn": 14, "noShowRate": 0.125, "cancellationRate": 0.0638 },
  "resources": [                           // busiest first (utilization, then booked hours)
    { "resourceId": "…", "resourceName": "Meeting Room A", "resourceTypeId": "…",
      "resourceTypeName": "Meeting Room", "status": "Active", "reservations": 12, "cancelled": 1,
      "bookedHours": 30.5, "workingHoursBooked": 28, "utilization": 0.1414,
      "noShows": 1, "checkedIn": 6, "noShowRate": 0.1429 }
  ],
  "byType": [ { "resourceTypeId": "…", "resourceTypeName": "Meeting Room", "resources": 3, "reservations": 20,
                "cancelled": 2, "bookedHours": 55, "workingHoursBooked": 50, "workingHoursAvailable": 594, "utilization": 0.0842,
                "noShows": 1, "checkedIn": 9, "noShowRate": 0.1 } ],
  "topUsers": [ { "userId": "…", "displayName": "Ayşe Yılmaz", "reservations": 9, "bookedHours": 21.5 } ],  // at most 5
  "heatMap": [                             // Monday to Sunday (ADR-0044)
    { "day": "Monday", "hours": [0, 0, 0, 0, 0, 0, 0, 0, 0.05, 0.4, 0.62, /* … 24 in all */] }
  ]
}
```

What the numbers mean (ADR-0017):
- **`reservations` / `cancelled`**: `Confirmed` / `Cancelled` reservations whose time overlaps the
  range. One that spans the edge counts once.
- **`bookedHours`**: the part of each `Confirmed` reservation inside the range, whenever it falls,
  nights and weekends included.
- **`workingHoursBooked`**: the same, counting only the office's hours (see Booking rules: Monday
  to Friday, 09:00-18:00, until an Admin changes them), in the report's time zone.
- **`utilization`**: `workingHoursBooked` divided by the office hours available, from 0 to 1. Per
  resource, that's `workingHoursPerResource`. For a type or the totals, it's that times the number
  of resources. A range with no weekday gives 0.
- **Which resources appear**: every `Active` resource, plus any other that had reservations in the
  range. Blocked windows are not subtracted from the available hours.
- **`noShows` / `checkedIn`** (ADR-0044): bookings released because nobody checked in (they are
  among `cancelled`), and `Confirmed` ones somebody checked in to. **`noShowRate`** is
  `noShows / (noShows + checkedIn)`: of the visits a check-in was asked for, the share nobody
  came to. 0 with none.
- **`cancellationRate`**: bookings cancelled by someone - `cancelled` less `noShows` - over every
  booking in the range, `reservations + cancelled`.
- **`heatMap`**: for each weekday and local hour (`hours[0]` is 00:00-01:00), the booked share of
  the listed resources' time in that hour, over the days of that weekday in the range, 0 to 1.
  `Confirmed` bookings only, nights and weekends included. On the day the clocks change, the
  missing hour reads 0 and the doubled one counts once, at most full.

## History (ADR-0052)

Every change to the rows below, written by the save that makes it, in the same transaction: who,
when, and each column before and after. Nothing in it is ever changed or deleted.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/audit?area=&resourceId=&entityType=&entityId=&userId=&from=&to=&before=&take=` | Admin | `GetAuditEntriesQuery` | newest first, `take` at a time (50 unless asked, 1-200), with `hasMore`; the next page with `before`, the last `id` shown. Every filter is optional, and they add up. `area`: `bookings`, `resources`, `rules`, `problems` or `accounts`, else 400 `"Choose bookings, resources, rules, problems or accounts."`. `resourceId`: what's about that resource - itself, its bookings and invitations, features, teams, photo, blocked windows and problems. `entityType` and `entityId`: one row's (`entityId` without `entityType` → 400). `userId`: what that person did. `from`, `to`: instants, `from` in and `to` out (`to` not after `from` → 400). |

```json
{
  "items": [
    { "id": 1042, "at": "2026-10-19T08:12:03.123Z", "actor": "User", "userId": "…",
      "entityType": "Reservation", "entityId": "…", "action": "Updated", "resourceId": "…",
      "label": "2026-10-21T08:00:00.0000000Z 2026-10-21T09:00:00.0000000Z",
      "changes": [ { "property": "Status", "old": "Confirmed", "new": "Cancelled" } ] }
  ],
  "hasMore": true,
  "people": { "…": "Ayşe Yılmaz" },     // who did each, whose account, and people in the changes
  "resources": { "…": "Board Room" }    // the resources the page mentions, named as they are now
}
```

- **`actor`**: `User`, someone signed in, with `userId`; `Anonymous`, a request without an
  account - the door page (ADR-0050), signing up, resetting a password; `System`, a job - a
  booking released for want of a check-in, a request nobody approved in time.
- **`entityType`**, by `area`: `Reservation` and `Attendee` (an invitation) - bookings;
  `Resource`, `ResourceFeature`, `ResourceTeam`, `ResourcePhoto`, `ResourceBlock` (a blocked
  window) and `FloorPlan` - resources; `ResourceType` and `OfficeHours` - rules; `IssueReport` -
  problems; `User` and `UserRole` - accounts. **`entityId`** is the row's key, two joined with
  `|`: an invitation's booking and person, a team's resource and team, a role's person and role.
- **`action`**: `Created`, `Updated` or `Deleted`. **`changes`**: every column a row was made
  with, or had when deleted; for `Updated`, only those that changed. Values are text: instants in
  UTC (ISO 8601), dates `yyyy-MM-dd`, times `HH:mm`, enums by name, `true`/`false`, `null` for
  none. A secret - `CheckInCode`, `DoorScreenTokenHash`, `PasswordHash` - reads `"***"`, or
  `null` without one; replaced, it's `"***"` to `"***"`.
- **`label`**: the row as it was then, in a few words: a resource's, a kind's or a feature's
  name, a floor's location, a problem's category, a person's name, a role, or a booking's, an
  invitation's or a blocked window's start and end, two UTC instants. `null` when there's
  nothing to say (office hours, a team, a photo).
- Not in it: reminders sent and other bookkeeping, favourites, waiting lists, the inbox, calendar
  links, sign-ins, pictures' bytes, and what's written without loading the row first - the inbox
  marked read, a language, one's own name.

## Assistant

Optional (ADR-0029): answers only when the server has `Assistant:ApiKey`.

| Method | Path | Auth | Command/Query | Notes |
|---|---|---|---|---|
| GET | `/api/assistant` | any authenticated user | `GetAssistantStatusQuery` | → 200 `{ enabled }`: whether this server has an assistant. The app shows it only then. |
| POST | `/api/assistant/messages` | any authenticated user | `AskAssistantCommand` | body: `{ messages: [{ role, text }], timeZone? }` → 200 `{ reply, proposals }`. 400, 429 per user, 503 - see below. |

- **`messages`** is the whole conversation so far, oldest first: `role` is `"user"` or
  `"assistant"`, and the last one is the user's new question. At most 40 messages of up to
  2,000 characters each. The server keeps nothing between requests.
- **`timeZone`**: an IANA id, the browser's. "Tomorrow at 10" is worked out in it; omitted → UTC,
  unknown → 400.
- **`reply`** is plain text. Lines starting with `- ` are a list, and a blank line ends a
  paragraph.
- **`proposals`**: up to 3 cards, and nothing has happened yet. Pressing a card's button is the
  app's own request:

  ```json
  { "kind": "book", "resourceId": "…", "reservationId": null, "resourceName": "Meeting Room A",
    "startDateTime": "2026-10-01T11:00:00Z", "endDateTime": "2026-10-01T12:00:00Z", "note": "Sprint planning" }
  ```

  - `kind: "book"`: send `POST /api/reservations` with `resourceId`, the times and the note.
    The proposal checked that the resource was free, but the booking is what decides: it can
    still get a 409.
  - `kind: "cancel"`: send `POST /api/reservations/{reservationId}/cancel`. The rest describes
    the reservation.
- **Errors**:
  - 400 when there are no messages, more than 40, the last isn't the user's, one is empty or
    longer than 2,000 characters, a role is unknown, or the time zone is unknown.
  - 429 after `RateLimiting:AssistantPermitsPerMinute` questions in a minute from one user
    (20 by default), with `Retry-After` and "You've asked the assistant a lot in the last
    minute. Wait a moment and try again.".
  - 503 "The assistant isn't set up on this server." without a key, and "The assistant can't
    answer right now. Try again in a moment." when the model can't be reached, refuses the
    key, or the answer takes longer than `Assistant:TimeoutSeconds` (90 by default).

## Real-time (SignalR)

| Hub | Path | Events |
|---|---|---|
| `ReservationHub` | `/hubs/reservations` | `ReservationCreated`, `ReservationUpdated`, `ReservationCancelled` - each carries enough of the reservation's shape for an open calendar/dashboard to patch its view without a refetch. `ReservationStartingSoon` - the owner's reminder, sent to that user only. `ReservationReleased` - also to the owner only: their booking was released because nobody checked in (ADR-0030). `InboxMessageReceived` - a message to the user's inbox, to that user only, carrying the message (ADR-0032). `ReservationReleaseWarning` - to the owner and those invited: nobody has checked in yet, and it's released in five minutes, or less with a shorter grace (ADR-0034, ADR-0040). `ReservationEndingSoon` - to the owner only: their booking under way ends within ten minutes; do they need longer (ADR-0033)? `IssueReported`, `IssueUpdated` - a problem reported at a resource, or its report moved on, carrying the report; to the Admins and the Manager of the team the resource belongs to alone (ADR-0037). Events on a shared resource go to everyone; on a team resource only to that resource's teams, the Admins and the reservation's owner (ADR-0022) - the owner may get such an event twice, so apply events by id. |

Connecting takes the access token in the `access_token` query parameter, since a browser
can't put a header on a WebSocket handshake. The rules under Auth apply: a guest or a dead
token gets 401, an account still on a temporary password 403, and signing out or a change to
the account cuts its open connections.

All three events carry the reservation object shown under Reservations above, as it is after
the change. For `ReservationUpdated` the resource or the times may be different from
before, so screens should replace the entry by `id` rather than patch it in place. Every
event includes
`userDisplayName`, so a screen can say who just booked or cancelled. Handlers raise them
through `IReservationNotifier` only after the change is committed.
`SignalRReservationNotifier` sends each event to everyone who may see the resource (above),
and does not use the HTTP request's cancellation token: a closed tab must not swallow a change
that already committed. Enum values in the payload are names (`"Confirmed"`), same as the
HTTP API. A client that missed events while disconnected catches up by refetching when
the connection comes back; the broadcast is not a queue.

**Reminders (ADR-0018).** `ReservationStartingSoon` carries the same reservation object and goes
only to the owner's open connections. A background job checks every 30 seconds
(`Reminders:IntervalSeconds`) and sends it once, as soon as `startDateTime - reminderMinutes`
has passed, so it can be up to one interval late, never early. It isn't sent for a cancelled
reservation, or once the reservation has started. Moving the start or changing `reminderMinutes`
re-arms it for the new moment, while changing only the end or the note doesn't. A reminder that
finds the owner offline isn't queued or repeated.

**Running over (ADR-0033).** `ReservationEndingSoon` carries the reservation and goes only to
the owner's open connections, from a job that looks every 30 seconds
(`EndingSoon:IntervalSeconds`; `EndingSoon:Enabled: false` switches it off): once per end, in
the last ten minutes of a booking under way. A new end re-arms it. One that finds the owner
offline isn't repeated.

**Inbox (ADR-0032).** `InboxMessageReceived` carries the message as `GET /api/inbox` returns it,
sent once its change is committed, to its recipient's connections only. One that finds them
offline isn't repeated: the inbox and `unread-count` have it.

**Problem reports (ADR-0037).** `IssueReported` and `IssueUpdated` carry the report as
`GET /api/issues` returns it, once the change is committed, to the Admins' group and, when the
resource belongs to one team alone, that team's Manager. Nobody else hears them. The reporter
learns of the fix from an `IssueResolved` inbox message (`InboxMessageReceived`).

**Check-in (ADR-0030).** A check-in is a `ReservationUpdated` with `checkedInAt` set. A release
reaches everyone who may see the resource as `ReservationCancelled`, with `releasedAt` set, so
calendars free the slot; the owner also gets `ReservationReleased` with the same reservation,
to be told why it's gone.

## Conventions

- Timestamps are UTC ISO-8601 over the wire; the frontend converts to local time for
  display. A timestamp sent without an offset is treated as UTC.
- Enums are serialized as their names (`"Active"`, `"Maintenance"`), not numbers, both in
  responses and in request bodies/query strings.
- A body that can't be parsed (a malformed date, an unknown enum name) gets a 400 whose
  `errors` key is the JSON path (`"$.status"`) with the generic message `"The input was not
  valid."` - the serializer's own message isn't passed through.
- List endpoints that can grow (reservations, resources) should be paginated once real
  data volume shows up - not needed for the MVP's expected data size.
- DTOs are never the EF entities directly (see `docs/DECISIONS.md`, ADR-0002).
- Every endpoint requires an authenticated user unless it's explicitly marked anonymous
  (ADR-0008) - "none" in an Auth column above means `[AllowAnonymous]`.
- Error status codes: 400 validation (`errors` holds a field → messages map), 401 missing/
  invalid token or failed login, 403 authenticated but not allowed (e.g. non-Admin), 409
  business-rule conflict (e.g. overlapping reservation), 429 too many login attempts,
  questions to the assistant, check-ins or problem reports, 500 unexpected, 503 the assistant is off or can't answer.
- **Languages (ADR-0023).** Every message a person reads - `title`, `detail`, validation
  messages, Identity's password rules - is in the language `Accept-Language` asks for:
  Turkish (`tr`, `tr-TR`, …) or English. No header, or any other language, gets English, so
  tools and scripts see the same messages as always. The frontend sends the app's own
  language, not the browser's.
  - Field keys in `errors` (`"EndDateTime"`) and enum values never change with the language;
    only the text does.
  - A 409 a screen may need to act on also carries a stable `code`, since its wording depends
    on the language: `resource-unavailable`, `resource-blocked`, `reservation-overlaps`,
    `resource-has-reservations`,
    `block-overlaps-block`, `block-overlaps-reservations`, `block-move-unavailable`,
    `check-in-not-used`,
    `nothing-to-check-in`, `issue-already-reported`, `issue-resolved`, `booking-limit`,
    `visits-full`, `visit-arrived`, `visit-not-arrived`, `visit-closed`,
    `closed-day-exists`, `closed-day-has-bookings`. A series date skipped outside office hours
    has `code: "outside-office-hours"`, one on a day the office is closed `code: "office-closed"`. The 403 for a pending password
    change has `code: "password-change-required"` (ADR-0021).
  - Emails are written in the recipient's language: the one they last signed in with, saved
    on their account. Until then, the language of the request that sends the email (for a new
    account, whoever created it; for a sign-up, the applicant's).
  - Messages that come from ASP.NET Core itself rather than SmartDesk - an unparseable body's
    `"The input was not valid."`, an empty 401 from the token check - stay in English.

## Health

| Method | Path | Auth | Notes |
|---|---|---|---|
| GET | `/health` | none | `200 Healthy` when the API can reach PostgreSQL and the database has no pending migrations, `503 Unhealthy` otherwise. Plain text, for container health checks and uptime monitors. |
| GET | `/health/live` | none | `200 Healthy` while the process runs, whatever the database says: for a liveness probe (ADR-0053). Plain text. |
