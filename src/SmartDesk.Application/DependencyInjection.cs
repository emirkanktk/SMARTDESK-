using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using SmartDesk.Application.Common.Behaviors;
using SmartDesk.Application.Features.Accounts.Common;
using SmartDesk.Application.Features.Approvals.Common;
using SmartDesk.Application.Features.Auth.Common;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Features.ClosedDays.Common;
using SmartDesk.Application.Features.Issues.Common;
using SmartDesk.Application.Features.Meetings.Common;
using SmartDesk.Application.Features.Push.Common;
using SmartDesk.Application.Features.Reservations.Commands.CreateReservation;
using SmartDesk.Application.Features.Reservations.Commands.UpdateReservation;
using SmartDesk.Application.Features.Reservations.Common;
using SmartDesk.Application.Features.ResourceBlocks.Common;
using SmartDesk.Application.Features.Resources.Common;
using SmartDesk.Application.Features.Visits.Common;
using SmartDesk.Application.Features.Waitlist.Offers;
using SmartDesk.Application.Resources;

namespace SmartDesk.Application;

public static class DependencyInjection
{
    // MediatR asks for a license key in production (MediatR:LicenseKey; a free Community one for
    // individuals and small companies, ADR-0068). Without one it works the same, and says so in
    // the log.
    public static IServiceCollection AddApplication(this IServiceCollection services, string? mediatRLicenseKey = null)
    {
        services.AddMediatR(cfg =>
        {
            if (!string.IsNullOrWhiteSpace(mediatRLicenseKey))
            {
                cfg.LicenseKey = mediatRLicenseKey;
            }

            cfg.RegisterServicesFromAssembly(typeof(AssemblyReference).Assembly);
            // Outermost: a request's freed times are offered to the waiting list only once it
            // has succeeded (ADR-0043).
            cfg.AddOpenBehavior(typeof(OfferFreedSlotsBehavior<,>));
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });
        services.AddScoped<FreedSlots>();

        services.AddValidatorsFromAssembly(typeof(AssemblyReference).Assembly);
        services.AddScoped<AccountCreation>();

        // Signing in with a password or a passkey: a session, and a word to the account's owner
        // when it's on a browser the account didn't know (ADR-0062).
        services.AddScoped<SessionIssuer>();
        services.AddScoped<ResourceReader>();
        services.AddScoped<IssueReader>();
        services.AddScoped<Invitees>();
        services.AddScoped<MeetingInvitations>();
        services.AddScoped<VisitSteps>();

        // Every rule for what a booking is for, in one place (ADR-0046).
        services.AddScoped<BookingPolicy>();

        // Bookings that wait for an Admin's approval (ADR-0049).
        services.AddScoped<BookingApprovals>();

        // Where a closed resource's bookings go instead of being cancelled (ADR-0070).
        services.AddScoped<BookingMoves>();

        // Closing the office for a day, and what it does to the bookings on it (ADR-0071).
        services.AddScoped<OfficeClosing>();

        // A booking or a move that clashes says what would do instead (ADR-0042). Registered
        // after MediatR's own, so it runs inside validation: a request that isn't valid never
        // gets this far.
        services.AddScoped<BookingSuggester>();
        // What reaches one person live goes to their phones and browsers too (ADR-0056); the API
        // sends each event to these beside SignalR.
        services.AddScoped<PushReservationNotifier>();
        services.AddScoped<PushInboxNotifier>();
        services.AddTransient<IPipelineBehavior<CreateReservationCommand, ReservationDto>, BookingSuggestionsBehavior<CreateReservationCommand>>();
        services.AddTransient<IPipelineBehavior<UpdateReservationCommand, ReservationDto>, BookingSuggestionsBehavior<UpdateReservationCommand>>();

        // FluentValidation's own messages ("'Name' must not be empty.") follow the UI culture,
        // which the API sets for every request from Accept-Language (ADR-0023). Field names in
        // them come from Messages too; the English ones are what FluentValidation would show
        // anyway ("Start Date Time"), so English messages read as they always have.
        ValidatorOptions.Global.LanguageManager.Culture = null;
        ValidatorOptions.Global.DisplayNameResolver = (_, member, _) =>
            member is null ? null : Messages.ResourceManager.GetString($"Property_{member.Name}");

        return services;
    }
}
