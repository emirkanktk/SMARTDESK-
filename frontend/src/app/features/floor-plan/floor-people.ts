import { Component, input, output } from '@angular/core';

/** How someone on the plan is to the user (ADR-0066): the user, in their team, or anyone else. */
export type Relation = 'me' | 'team' | 'other';

/** Someone at a place at the time the plan shows (ADR-0066). */
export interface SpotPerson {
  userId: string;
  name: string;
  /** "AY", for the circle that stands for them. */
  initials: string;
  relation: Relation;
}

/** A place someone is at, at the time the plan shows. */
export interface PresentPlace {
  resourceId: string;
  resourceName: string;
  /** Their booking's times: "09:00–17:00". */
  time: string;
  /** On the plan, so it can be pointed out there. */
  placed: boolean;
}

/** Someone on the floor at the time the plan shows, with each place they're at then. */
export interface PresentPerson extends SpotPerson {
  places: PresentPlace[];
}

/**
 * Who's on the floor at the time the plan shows (ADR-0066), the user first, then their team,
 * then anyone else, each with where they are and until when. Choosing a place points it out on
 * the plan; one that isn't on the plan yet is only named.
 */
@Component({
  selector: 'app-floor-people',
  styleUrl: './floor-people.scss',
  templateUrl: './floor-people.html',
})
export class FloorPeople {
  readonly people = input.required<PresentPerson[]>();
  /** A place to point out on the plan, by its resource's id. */
  readonly show = output<string>();

  protected showLabel(place: PresentPlace): string {
    return $localize`:@@floorPeople.show:Show ${place.resourceName}:resource: on the plan`;
  }
}
