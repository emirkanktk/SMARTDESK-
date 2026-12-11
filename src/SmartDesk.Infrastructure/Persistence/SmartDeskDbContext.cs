using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Entities;
using SmartDesk.Domain.Rules;
using SmartDesk.Infrastructure.Identity;
using SmartDesk.Infrastructure.Persistence.Auditing;
using SmartDesk.Infrastructure.Persistence.Seed;

namespace SmartDesk.Infrastructure.Persistence;

public class SmartDeskDbContext(DbContextOptions<SmartDeskDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IApplicationDbContext, IDataProtectionKeyContext
{
    // The keys that protect what the app hands out to read back later - passkey challenges,
    // password reset links - kept here, so a restart or another instance can still read them
    // (ADR-0068).
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<ResourceType> ResourceTypes => Set<ResourceType>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<ResourceFeature> ResourceFeatures => Set<ResourceFeature>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<ResourceBlock> ResourceBlocks => Set<ResourceBlock>();
    public DbSet<ResourceTeam> ResourceTeams => Set<ResourceTeam>();
    public DbSet<ResourcePhoto> ResourcePhotos => Set<ResourcePhoto>();
    public DbSet<FloorPlan> FloorPlans => Set<FloorPlan>();
    public DbSet<ReservationAttendee> ReservationAttendees => Set<ReservationAttendee>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<ReservationSeries> ReservationSeries => Set<ReservationSeries>();
    public DbSet<IssueReport> IssueReports => Set<IssueReport>();
    public DbSet<IssueReportPhoto> IssueReportPhotos => Set<IssueReportPhoto>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();
    public DbSet<OfficeHours> OfficeHours => Set<OfficeHours>();
    public DbSet<ClosedDay> ClosedDays => Set<ClosedDay>();
    public DbSet<CalendarFeed> CalendarFeeds => Set<CalendarFeed>();
    public DbSet<FavoriteResource> FavoriteResources => Set<FavoriteResource>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<LobbyScreen> LobbyScreens => Set<LobbyScreen>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<NotificationPreferences> NotificationPreferences => Set<NotificationPreferences>();
    public DbSet<MorningSummaryDay> MorningSummaryDays => Set<MorningSummaryDay>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<KnownDevice> KnownDevices => Set<KnownDevice>();

    // Identity's tables as of version 3, which adds AspNetUserPasskeys (ADR-0057). Identity reads
    // the version from the app's options (StoreOptions.SchemaVersion), so a context made without
    // them - as the integration tests' migrator is - has to be given them too.
    public static readonly Version IdentitySchemaVersion = IdentitySchemaVersions.Version3;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            // Existing accounts get "now" as their creation time (and Status 0, Active).
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
            entity.Property(e => e.Language).HasMaxLength(8);

            // A team is the users pointing at the same Manager. Restrict: a Manager with members
            // can't be deleted out from under them (only unapproved sign-ups are ever deleted).
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.ManagerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ResourceType>(entity =>
        {
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.HasIndex(e => e.Name).IsUnique();
            entity.HasData(ResourceTypeSeedData.All);
        });

        // The office's hours (ADR-0046): one row, there from the migration on, which an Admin
        // changes but nobody adds to or removes.
        builder.Entity<OfficeHours>(entity =>
        {
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.TimeZone).IsRequired().HasMaxLength(100);
            entity.HasData(OfficeHoursSeedData.Default);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_OfficeHours_Single", $"\"Id\" = {Domain.Entities.OfficeHours.SingletonId}");
                t.HasCheckConstraint("CK_OfficeHours_OpensBeforeCloses", "\"OpensAt\" < \"ClosesAt\"");
                t.HasCheckConstraint("CK_OfficeHours_Workdays", "\"Workdays\" BETWEEN 1 AND 127");
            });
        });

        // The days the office is closed (ADR-0071): one row a day, found by its date - every
        // booking looks for the ones it falls on. A day that closes early closes after midnight.
        builder.Entity<ClosedDay>(entity =>
        {
            entity.Property(e => e.Name).IsRequired().HasMaxLength(ClosedDayRules.MaxNameLength);
            entity.HasIndex(e => e.Date).IsUnique();
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_ClosedDays_ClosesAfterMidnight", "\"ClosesAt\" IS NULL OR \"ClosesAt\" > '00:00:00'"));
        });

        // What each person wants on their devices (ADR-0072), one row a person who changed
        // anything; quiet hours have both ends or neither, and aren't empty.
        builder.Entity<NotificationPreferences>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).ValueGeneratedNever();
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_NotificationPreferences_QuietHours",
                "(\"QuietFrom\" IS NULL AND \"QuietUntil\" IS NULL) OR (\"QuietFrom\" IS NOT NULL AND \"QuietUntil\" IS NOT NULL AND \"QuietFrom\" <> \"QuietUntil\")"));
        });

        // The days the morning summary went out (ADR-0072): the day is the key, so it goes once.
        builder.Entity<MorningSummaryDay>(entity => entity.HasKey(e => e.Date));

        // The history of changes (ADR-0052): written by the saves themselves, never changed, and
        // listed newest first by Id. Indexed for its filters: one row's history, one resource's,
        // one person's, and a time range.
        builder.Entity<AuditEntry>(entity =>
        {
            entity.Property(e => e.EntityType).IsRequired().HasMaxLength(32);
            entity.Property(e => e.EntityId).IsRequired().HasMaxLength(AuditInterceptor.EntityIdLength);
            entity.Property(e => e.Label).HasMaxLength(AuditInterceptor.LabelLength);
            entity.Property(e => e.Changes).IsRequired().HasColumnType("jsonb");
            entity.HasIndex(e => new { e.EntityType, e.EntityId });
            entity.HasIndex(e => e.ResourceId);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.At);
        });

        // Favourite resources (ADR-0051): one row per account and resource, the account id first
        // so someone's list is one range of the key. They go with their resource.
        builder.Entity<FavoriteResource>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.ResourceId });
            entity.HasOne(e => e.Resource)
                .WithMany()
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Devices that get notifications (ADR-0056): one row each, found by its push service address,
        // and listed by account when one goes out. No foreign key across the Identity boundary. The
        // keys are base64url: 87 characters for the public key, 22 for the secret.
        builder.Entity<PushSubscription>(entity =>
        {
            entity.Property(e => e.Endpoint).IsRequired().HasMaxLength(PushRules.MaxEndpointLength);
            entity.Property(e => e.P256dh).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Auth).IsRequired().HasMaxLength(32);
            entity.HasIndex(e => e.Endpoint).IsUnique();
            entity.HasIndex(e => e.UserId);
        });

        // Announcements (ADR-0065): the ones still showing are found by their end. The tone is
        // kept by name, as other enums written for people to read are.
        builder.Entity<Announcement>(entity =>
        {
            entity.Property(e => e.Title).IsRequired().HasMaxLength(AnnouncementRules.MaxTitleLength);
            entity.Property(e => e.Body).HasMaxLength(AnnouncementRules.MaxBodyLength);
            entity.Property(e => e.Tone).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(e => e.EndsAt);
        });

        // Lobby screens (ADR-0064): each found by the SHA-256 of the token it presents, 64 hex
        // digits. Location is a floor's name, as resources keep it.
        builder.Entity<LobbyScreen>(entity =>
        {
            entity.Property(e => e.Name).IsRequired().HasMaxLength(LobbyScreenRules.MaxNameLength);
            entity.Property(e => e.Location).HasMaxLength(200);
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(e => e.TokenHash).IsUnique();
        });

        // Visitors (ADR-0069): a host's own listed by time, a day's for reception and the old ones
        // that go by their time, the ones just arrived for the lobby screens' welcome. An
        // invitation is found by its id, then its token's SHA-256 checked. No foreign key across
        // the Identity boundary.
        builder.Entity<Visit>(entity =>
        {
            entity.Property(e => e.VisitorName).IsRequired().HasMaxLength(VisitRules.MaxNameLength);
            entity.Property(e => e.VisitorCompany).HasMaxLength(VisitRules.MaxCompanyLength);
            entity.Property(e => e.Note).HasMaxLength(VisitRules.MaxNoteLength);
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(e => new { e.HostUserId, e.ExpectedAt });
            entity.HasIndex(e => e.ExpectedAt);
            entity.HasIndex(e => e.ArrivedAt);
        });

        // Personal calendar links (ADR-0048), one per account: keyed by the account id, with no
        // foreign key across the Identity boundary. A calendar app's fetch finds its link by the
        // SHA-256 of the token it presents, 64 hex digits.
        builder.Entity<CalendarFeed>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).ValueGeneratedNever();
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(e => e.TokenHash).IsUnique();
        });

        builder.Entity<Resource>(entity =>
        {
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Location).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.CheckInCode).IsRequired().HasMaxLength(CheckInRules.CodeLength);
            // SHA-256 of a door screen's token, as 64 hex digits (ADR-0034).
            entity.Property(e => e.DoorScreenTokenHash).HasMaxLength(64);

            entity.HasOne(e => e.ResourceType)
                .WithMany(rt => rt.Resources)
                .HasForeignKey(e => e.ResourceTypeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Sign-in sessions (ADR-0026): looked up by the hash of the refresh token presented,
        // which may be the current one or, for a few seconds, the one before.
        builder.Entity<UserSession>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(64);
            entity.Property(e => e.PreviousTokenHash).HasMaxLength(64);
            entity.Property(e => e.SessionStamp).IsRequired().HasMaxLength(32);
            entity.Property(e => e.SignInMethod).HasConversion<string>().HasMaxLength(16);
            entity.Property(e => e.UserAgent).HasMaxLength(UserSession.MaxUserAgentLength);
            entity.HasIndex(e => e.TokenHash).IsUnique();
            entity.HasIndex(e => e.PreviousTokenHash);
            entity.HasIndex(e => e.UserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // The browsers each account signed in on (ADR-0062): found by the account and the SHA-256
        // of the token a browser presents, 64 hex digits, which several accounts may share.
        builder.Entity<KnownDevice>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(64);
            entity.HasIndex(e => new { e.UserId, e.TokenHash }).IsUnique();
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A resource's photo: one row keyed by the resource, deleted with it.
        builder.Entity<ResourcePhoto>(entity =>
        {
            entity.HasKey(e => e.ResourceId);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Data).IsRequired();
            entity.HasOne<Resource>()
                .WithOne(r => r.Photo)
                .HasForeignKey<ResourcePhoto>(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A floor's drawing (ADR-0041): one row per location, as long as a resource's Location
        // may be. Not tied to the resources by a key: a plan may come before them.
        builder.Entity<FloorPlan>(entity =>
        {
            entity.HasKey(e => e.Location);
            entity.Property(e => e.Location).HasMaxLength(200);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Data).IsRequired();
        });

        // ADR-0022. The team id is a Manager's account id, with no foreign key across the
        // Identity boundary; indexed for "which resources does this team have".
        builder.Entity<ResourceTeam>(entity =>
        {
            entity.HasKey(e => new { e.ResourceId, e.TeamId });
            entity.HasIndex(e => e.TeamId);
            entity.HasOne(e => e.Resource)
                .WithMany(r => r.Teams)
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ResourceFeature>(entity =>
        {
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);

            entity.HasOne(e => e.Resource)
                .WithMany(r => r.Features)
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Reservation>(entity =>
        {
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.Property(e => e.DeclineReason).HasMaxLength(500);

            // What waits for an Admin's approval (ADR-0049): their list, and the job that lets
            // the undecided go at their start.
            entity.HasIndex(e => e.StartDateTime, "IX_Reservations_AwaitingApproval")
                .HasFilter("\"Status\" = 2");

            entity.HasOne(e => e.Resource)
                .WithMany(r => r.Reservations)
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Speeds up the overlap-check query (same resource, active reservations) that
            // CreateReservationCommand will run on every write.
            entity.HasIndex(e => new { e.ResourceId, e.Status, e.StartDateTime, e.EndDateTime });

            // The reminder job (ADR-0018) looks every 30 seconds for reminders still to send
            // among reservations starting soon; this keeps that to a scan of just those rows.
            entity.HasIndex(e => e.StartDateTime)
                .HasDatabaseName("IX_Reservations_PendingReminders")
                .HasFilter("\"ReminderMinutes\" IS NOT NULL AND \"ReminderSentAt\" IS NULL");

            // Likewise for the release job (ADR-0030): confirmed bookings that need a check-in
            // nobody has made yet. A booking leaves it when checked in, released or cancelled.
            // Named, because an unnamed HasIndex on the same column would be the index above.
            entity.HasIndex(e => e.StartDateTime, "IX_Reservations_AwaitingCheckIn")
                .HasFilter("\"CheckInRequired\" AND \"CheckedInAt\" IS NULL AND \"Status\" = 0");

            // Business rule 2, enforced by the database as well as the validator.
            entity.ToTable(t => t.HasCheckConstraint(
                ReservationConstraints.EndAfterStart, "\"EndDateTime\" > \"StartDateTime\""));

            // Business rule 1's hard guarantee is a PostgreSQL exclusion constraint
            // (ReservationConstraints.NoOverlap). EF can't model it, so it's created in raw SQL
            // by the AddReservationOverlapConstraint migration - see ADR-0011 - and widened to
            // requests waiting for approval by AddBookingApproval (ADR-0049).

            // The dates of a series (ADR-0035), e.g. to cancel the rest of it. Bookings are
            // cancelled rather than deleted, and so are series, so nothing cascades.
            entity.HasOne(e => e.Series)
                .WithMany()
                .HasForeignKey(e => e.SeriesId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => e.SeriesId);
        });

        builder.Entity<WaitlistEntry>(entity =>
        {
            entity.HasOne(e => e.Resource)
                .WithMany()
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Who's waiting for a resource around a time that freed up (ADR-0043).
            entity.HasIndex(e => new { e.ResourceId, e.StartDateTime, e.EndDateTime });

            // Someone's own list.
            entity.HasIndex(e => e.UserId);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_WaitlistEntries_EndAfterStart", "\"EndDateTime\" > \"StartDateTime\""));
        });

        builder.Entity<ReservationSeries>(entity =>
        {
            entity.Property(e => e.TimeZone).IsRequired().HasMaxLength(100);
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_ReservationSeries_Interval", $"\"Interval\" BETWEEN 1 AND {RecurrenceRules.MaxInterval}"));
        });

        builder.Entity<ResourceBlock>(entity =>
        {
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(200);

            entity.HasOne(e => e.Resource)
                .WithMany(r => r.Blocks)
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Serves both "is this resource blocked for [start, end)?" on every booking and the
            // calendar's range query.
            entity.HasIndex(e => new { e.ResourceId, e.StartDateTime, e.EndDateTime });

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_ResourceBlocks_EndAfterStart", "\"EndDateTime\" > \"StartDateTime\""));
        });

        // ADR-0032. The attendee is an account id, with no foreign key across the Identity
        // boundary; indexed for "the meetings I'm invited to".
        builder.Entity<ReservationAttendee>(entity =>
        {
            entity.HasKey(e => new { e.ReservationId, e.UserId });
            entity.HasIndex(e => e.UserId);
            entity.Property(e => e.DeclineReason).HasMaxLength(500);
            entity.HasOne(e => e.Reservation)
                .WithMany(r => r.Attendees)
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // A message keeps its own copy of the meeting, so it outlives the booking it links to.
        builder.Entity<InboxMessage>(entity =>
        {
            entity.Property(e => e.ResourceName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.FormerResourceName).HasMaxLength(200);
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.HasOne<Reservation>()
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(e => e.Series)
                .WithMany()
                .HasForeignKey(e => e.SeriesId)
                .OnDelete(DeleteBehavior.SetNull);

            // Someone's inbox, newest first; and how many they haven't read, which the app asks
            // for on every page.
            entity.HasIndex(e => new { e.RecipientId, e.CreatedAt });
            entity.HasIndex(e => e.RecipientId, "IX_InboxMessages_Unread")
                .HasFilter("\"ReadAt\" IS NULL");
        });

        // ADR-0037. The reporter is an account id, with no foreign key across the Identity
        // boundary. Reports go with their resource, like its bookings.
        builder.Entity<IssueReport>(entity =>
        {
            entity.Property(e => e.Description).IsRequired().HasMaxLength(IssueRules.MaxDescriptionLength);
            entity.HasOne(e => e.Resource)
                .WithMany()
                .HasForeignKey(e => e.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // "Is this problem already reported here?" on every report, and the problems still
            // open on a resource, which the page its QR code opens asks for.
            entity.HasIndex(e => new { e.ResourceId, e.Status, e.Category });
            // The list for those who look after resources: newest first.
            entity.HasIndex(e => e.CreatedAt);
        });

        // A report's photo: one row keyed by the report, deleted with it.
        builder.Entity<IssueReportPhoto>(entity =>
        {
            entity.HasKey(e => e.IssueReportId);
            entity.Property(e => e.ContentType).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Data).IsRequired();
            entity.HasOne<IssueReport>()
                .WithOne(i => i.Photo)
                .HasForeignKey<IssueReportPhoto>(e => e.IssueReportId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        Database.BeginTransactionAsync(cancellationToken);

    public void DiscardChanges() => ChangeTracker.Clear();

    public async Task LockResourceForBookingAsync(Guid resourceId, CancellationToken cancellationToken = default)
    {
        // Row lock on the resource, held until the caller's transaction commits or rolls back.
        // Without it, several simultaneous bookings of one slot all pass the overlap check and
        // then pile up on the exclusion constraint, where PostgreSQL resolves the tangle by
        // aborting some with deadlocks (40P01) - observed as 500s in a 30-way race test.
        // Queued behind this lock, each request instead sees the previous winner's committed
        // row and gets a clean 409. It also keeps an admin from deactivating the resource
        // between the status check and the insert.
        //
        // SQLite (unit tests) has no row locks and a single connection, so nothing to do there.
        if (Database.IsNpgsql())
        {
            await Database.ExecuteSqlAsync(
                $"SELECT 1 FROM \"Resources\" WHERE \"Id\" = {resourceId} FOR UPDATE", cancellationToken);
        }
    }

    public async Task LockResourcesForBookingAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken = default)
    {
        // The same row locks as above, taken by one statement in the order of their ids:
        // PostgreSQL sorts the rows first and locks them as they come out, so two of these can't
        // each hold a resource the other waits for (ADR-0070).
        if (Database.IsNpgsql() && resourceIds.Count > 0)
        {
            var ids = resourceIds.Distinct().ToArray();
            await Database.ExecuteSqlAsync(
                $"SELECT 1 FROM \"Resources\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", cancellationToken);
        }
    }

    public async Task LockReservationAsync(Guid reservationId, CancellationToken cancellationToken = default)
    {
        if (Database.IsNpgsql())
        {
            await Database.ExecuteSqlAsync(
                $"SELECT 1 FROM \"Reservations\" WHERE \"Id\" = {reservationId} FOR UPDATE", cancellationToken);
        }
    }

    public async Task LockReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken = default)
    {
        if (Database.IsNpgsql() && reservationIds.Count > 0)
        {
            var ids = reservationIds.Distinct().ToArray();
            await Database.ExecuteSqlAsync(
                $"SELECT 1 FROM \"Reservations\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", cancellationToken);
        }
    }

    public async Task LockBookerAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // A person isn't a row here (accounts are Identity's), so a transaction-scoped advisory
        // lock stands for them: two keys, this lock's own space and the person's id folded to
        // 32 bits. Two people who fold alike just wait on each other.
        if (Database.IsNpgsql())
        {
            var bytes = userId.ToByteArray();
            var key = BitConverter.ToInt32(bytes, 0) ^ BitConverter.ToInt32(bytes, 4)
                ^ BitConverter.ToInt32(bytes, 8) ^ BitConverter.ToInt32(bytes, 12);
            await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({BookerLockSpace}, {key})", cancellationToken);
        }
    }

    // "SD" and 1: the first of SmartDesk's advisory lock spaces.
    private const int BookerLockSpace = 0x53440001;

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.ExclusionViolation,
            ConstraintName: ReservationConstraints.NoOverlap,
        })
        {
            // Two requests for the same slot raced past the handler's own overlap check; the
            // database let exactly one of them in. Report it to the loser the same way.
            throw new ConflictException(Messages.Booking_TakenResource, ex)
            {
                Code = ConflictCodes.ReservationOverlaps,
            };
        }
    }
}
