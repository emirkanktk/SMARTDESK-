import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FloorPeople, PresentPerson } from './floor-people';

const ME: PresentPerson = {
  userId: 'u-me',
  name: 'Ada Lovelace',
  initials: 'AL',
  relation: 'me',
  places: [{ resourceId: 'res-desk', resourceName: 'Desk D-1', time: '09:00–17:00', placed: true }],
};
const MEHMET: PresentPerson = {
  userId: 'u-mehmet',
  name: 'Mehmet Demir',
  initials: 'MD',
  relation: 'team',
  places: [
    { resourceId: 'res-room', resourceName: 'Board Room', time: '10:00–11:00', placed: true },
    { resourceId: 'res-booth', resourceName: 'Phone Booth', time: '11:00–11:30', placed: false },
  ],
};
const OKAN: PresentPerson = {
  userId: 'u-okan',
  name: 'Okan Arslan',
  initials: 'OA',
  relation: 'other',
  places: [
    { resourceId: 'res-room', resourceName: 'Board Room', time: '10:00–11:00', placed: true },
  ],
};

/** Visible text, its white space as it reads. */
const text = (element: Element) => element.textContent!.replace(/\s+/g, ' ').trim();

describe('FloorPeople', () => {
  let fixture: ComponentFixture<FloorPeople>;
  let element: HTMLElement;
  let shown: string[];

  beforeEach(async () => {
    fixture = TestBed.createComponent(FloorPeople);
    fixture.componentRef.setInput('people', [ME, MEHMET, OKAN]);
    shown = [];
    fixture.componentInstance.show.subscribe((id) => shown.push(id));
    element = fixture.nativeElement;
    await fixture.whenStable();
  });

  it('names everyone with their face, whose they are in words, and where they are until when', () => {
    expect(text(element.querySelector('h2')!)).toBe("Who's here 3");
    const rows = [...element.querySelectorAll('.person')];
    expect(
      rows.map((row) => [
        text(row.querySelector('.person-avatar')!),
        text(row.querySelector('.name')!),
        ...[...row.querySelectorAll('.places li')].map(text),
      ]),
    ).toEqual([
      ['AL', 'Ada Lovelace You', 'Desk D-1 09:00–17:00'],
      ['MD', 'Mehmet Demir Your team', 'Board Room 10:00–11:00', 'Phone Booth 11:00–11:30'],
      ['OA', 'Okan Arslan', 'Board Room 10:00–11:00'],
    ]);
    expect(rows[0].classList).toContain('me');
    const faces = rows.map((row) => row.querySelector('.person-avatar')!);
    expect(faces.map((face) => [...face.classList].sort().join(' '))).toEqual([
      'me person-avatar',
      'person-avatar team',
      'person-avatar',
    ]);
    expect(faces.every((face) => face.getAttribute('aria-hidden') === 'true')).toBe(true);
  });

  it('points a place on the plan out, and only names one that is not on it', async () => {
    const buttons = [...element.querySelectorAll<HTMLButtonElement>('button.place')];
    expect(buttons.map((b) => b.getAttribute('aria-label'))).toEqual([
      'Show Desk D-1 on the plan',
      'Show Board Room on the plan',
      'Show Board Room on the plan',
    ]);
    expect(text(element.querySelector('.place.unplaced')!)).toBe('Phone Booth');
    expect(element.querySelector('.place.unplaced')!.tagName).toBe('SPAN');

    buttons[1].click();
    await fixture.whenStable();

    expect(shown).toEqual(['res-room']);
  });
});
