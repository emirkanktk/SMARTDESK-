import { MoveOption, PlannedBooking } from '../app/core/models/resource-block.model';

/** Meeting Room B, a place a booking could move to, with everything the closed one has. */
export function fakeMoveOption(overrides: Partial<MoveOption> = {}): MoveOption {
  return {
    id: 'res-9',
    name: 'Meeting Room B',
    capacity: 8,
    location: 'Floor 2',
    missingFeatures: [],
    ...overrides,
  };
}

/**
 * Zeynep's booking on Thu 8 Oct, 10:00-11:00 local time, in the window a resource would be
 * closed for: it moves to Meeting Room B unless something else is chosen.
 */
export function fakePlannedBooking(overrides: Partial<PlannedBooking> = {}): PlannedBooking {
  return {
    reservationId: 'rsv-1',
    userId: 'u-zeynep',
    userDisplayName: 'Zeynep Kaya',
    startDateTime: new Date('2026-10-08T10:00').toISOString(),
    endDateTime: new Date('2026-10-08T11:00').toISOString(),
    status: 'Confirmed',
    note: null,
    people: 1,
    underWay: false,
    moveTo: 'res-9',
    options: [fakeMoveOption()],
    ...overrides,
  };
}
