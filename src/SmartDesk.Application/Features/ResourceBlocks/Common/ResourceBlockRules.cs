namespace SmartDesk.Application.Features.ResourceBlocks.Common;

public static class ResourceBlockRules
{
    // Long enough for a renovation or a car's service contract, short enough to catch a typo
    // in the year.
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(366);

    public const int MaxReasonLength = 200;

    // How many bookings one block may move (ADR-0070): a room booked several times a day for
    // the longest block, with room to spare.
    public const int MaxMoves = 2000;
}
