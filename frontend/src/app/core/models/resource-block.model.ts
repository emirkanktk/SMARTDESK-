// Shapes of the resource block endpoints - see docs/API_CONTRACTS.md, Resource blocks.

/** A window in which a resource can't be booked. Times are UTC ISO-8601 strings. */
export interface ResourceBlock {
  id: string;
  resourceId: string;
  resourceName: string;
  startDateTime: string;
  endDateTime: string;
  reason: string;
  createdByUserId: string;
}

/** Query for `GET /api/resource-blocks`: blocks overlapping [from, to), UTC ISO strings. */
export interface ResourceBlockQuery {
  from: string;
  to: string;
  resourceId?: string | null;
}

export interface CreateResourceBlockRequest {
  resourceId: string;
  startDateTime: string;
  endDateTime: string;
  reason: string;
  /**
   * Bookings in the window that move to another resource of the kind, and where (ADR-0070), as
   * the plan offered them; their people are told where and why.
   */
  moves?: BookingMove[];
  /**
   * The rest of the Confirmed bookings in the window are cancelled with it, and their people
   * told why (ADR-0038). Without it, they're a 409 to deal with first.
   */
  cancelReservations?: boolean;
}

/** A booking a block moves, and the resource it goes to (ADR-0070). */
export interface BookingMove {
  reservationId: string;
  resourceId: string;
}

/** Query for `GET /api/resource-blocks/plan`: the window a resource would be closed for. */
export interface ClosurePlanQuery {
  resourceId: string;
  startDateTime: string;
  endDateTime: string;
}

/** What closing a resource for a window would do to its bookings (ADR-0070), earliest first. */
export interface ClosurePlan {
  bookings: PlannedBooking[];
}

/**
 * A booking in the window. `moveTo` is where it goes unless another of `options` is chosen;
 * null when there's nowhere, or when it's under way: then it's cancelled with the block.
 */
export interface PlannedBooking {
  reservationId: string;
  userId: string;
  /** "Ayşe Yılmaz"; null when the account is gone. */
  userDisplayName: string | null;
  startDateTime: string;
  endDateTime: string;
  status: 'Confirmed' | 'Pending';
  note: string | null;
  /** The owner and everyone invited. */
  people: number;
  underWay: boolean;
  moveTo: string | null;
  /** The places it could go, best first. */
  options: MoveOption[];
}

/** A place a booking could move to, and which of the closed resource's features it hasn't. */
export interface MoveOption {
  id: string;
  name: string;
  capacity: number;
  location: string;
  missingFeatures: string[];
}

// Validation limits enforced by the API; the form mirrors them for fast feedback.
export const RESOURCE_BLOCK_LIMITS = {
  reasonMaxLength: 200,
  /** Longest block, in days of 24 hours of elapsed time. */
  maxDays: 366,
  /** How many minutes in the past a block may still start, as for a reservation. */
  pastStartGraceMinutes: 5,
} as const;
