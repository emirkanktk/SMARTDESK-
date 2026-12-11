using FluentValidation;
using SmartDesk.Application.Features.BookingRules.Common;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Rules;

namespace SmartDesk.Application.Features.ClosedDays.Common;

// What a closed day's own fields keep to (ADR-0071); whether its date can be closed depends on
// the office's today, which OfficeClosing.EnsureCanClose checks.
public static class ClosedDayValidation
{
    // A day that closes early closes on the quarter hour, as the office does (ADR-0046), and
    // after midnight: from midnight, it's closed all day.
    public static IRuleBuilderOptions<T, TimeOnly?> ValidClosingTime<T>(this IRuleBuilderInitial<T, TimeOnly?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(time => time is null || RuleBounds.IsOnQuarterHour(time.Value))
            .WithMessage(_ => Messages.OfficeHours_QuarterHours)
            .Must(time => time is null || time.Value > TimeOnly.MinValue)
            .WithMessage(_ => Messages.ClosedDays_ClosesAtMidnight);

    public static IRuleBuilderOptions<T, string> ValidName<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(ClosedDayRules.MaxNameLength)
            .Must(name => !name.Any(char.IsControl))
            .WithMessage(_ => Messages.Validation_NoControlCharacters);

    // A year whose holidays are known: 400 with the ones that are, otherwise.
    public static IRuleBuilderOptions<T, int> KnownHolidayYear<T>(this IRuleBuilder<T, int> rule) =>
        rule.Must(TurkishPublicHolidays.IsKnown)
            .WithMessage((_, year) => string.Format(
                Messages.ClosedDays_UnknownYear, year, string.Join(", ", TurkishPublicHolidays.KnownYears)));
}
