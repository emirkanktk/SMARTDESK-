import { AuditEntry } from '../../core/models/audit.model';
import {
  AuditContext,
  actionLabel,
  actorLabel,
  changeLines,
  entityLabel,
  subject,
} from './audit-text';

// Local wall-clock times as the UTC ISO strings the API keeps, whatever zone the tests run in.
const utc = (local: string) => new Date(local).toISOString();

const context: AuditContext = {
  people: { 'u-ayse': 'Ayşe Yılmaz', 'u-selin': 'Selin Kaya', 'u-mehmet': 'Mehmet Demir' },
  resources: { 'res-board': 'Board Room', 'res-desk': 'Desk 3-01' },
  types: { 'type-room': 'Meeting Room' },
  locale: 'en-US',
};

function entry(overrides: Partial<AuditEntry>): AuditEntry {
  return {
    id: 1,
    at: utc('2026-10-19T10:00'),
    actor: 'User',
    userId: 'u-ayse',
    entityType: 'Reservation',
    entityId: 'rsv-1',
    action: 'Created',
    resourceId: 'res-board',
    label: `${utc('2026-10-19T11:00')} ${utc('2026-10-19T12:00')}`,
    changes: [],
    ...overrides,
  };
}

describe('audit text', () => {
  it('names the kind, what was done, and who did it', () => {
    expect(entityLabel('Reservation')).toBe('Booking');
    expect(entityLabel('UserRole')).toBe('Role');
    expect(entityLabel('Unknown')).toBe('Unknown');
    expect(actionLabel('Deleted')).toBe('Removed');
    expect(actorLabel(entry({}), context.people)).toBe('Ayşe Yılmaz');
    expect(actorLabel(entry({ userId: 'u-gone' }), context.people)).toBe('Someone');
    expect(actorLabel(entry({ actor: 'Anonymous', userId: null }), context.people)).toBe(
      'Someone without an account',
    );
    expect(actorLabel(entry({ actor: 'System', userId: null }), context.people)).toBe(
      'SmartDesk, by itself',
    );
  });

  it("says which row it was: a booking's resource and times, a role and whose", () => {
    expect(subject(entry({}), context)).toBe('Board Room · Mon 19 Oct 2026, 11:00-12:00');
    expect(subject(entry({ entityType: 'Resource', label: 'Old name' }), context)).toBe(
      'Board Room',
    );
    expect(subject(entry({ entityType: 'IssueReport', label: 'AirConditioning' }), context)).toBe(
      'Board Room · Air conditioning',
    );
    expect(
      subject(
        entry({
          entityType: 'UserRole',
          resourceId: null,
          label: 'Manager',
          changes: [{ property: 'UserId', old: null, new: 'u-mehmet' }],
        }),
        context,
      ),
    ).toBe('Manager · Mehmet Demir');
    expect(
      subject(entry({ entityType: 'OfficeHours', resourceId: null, label: null }), context),
    ).toBe('');
  });

  it("names a passkey and whose it is, and doesn't repeat the person below (ADR-0057)", () => {
    const removed = entry({
      entityType: 'Passkey',
      entityId: 'AQID',
      action: 'Deleted',
      resourceId: null,
      label: 'iPhone',
      changes: [{ property: 'UserId', old: 'u-ayse', new: null }],
    });

    expect(entityLabel('Passkey')).toBe('Passkey');
    expect(subject(removed, context)).toBe('iPhone · Ayşe Yılmaz');
    expect(changeLines(removed, context)).toEqual([]);
  });

  it('says what changed in words, before and after', () => {
    const lines = changeLines(
      entry({
        action: 'Updated',
        changes: [
          { property: 'Status', old: 'Confirmed', new: 'Cancelled' },
          { property: 'StartDateTime', old: utc('2026-10-19T11:00'), new: utc('2026-10-19T13:30') },
          { property: 'CheckedInByUserId', old: null, new: 'u-selin' },
          { property: 'CheckInRequired', old: 'false', new: 'true' },
          { property: 'ResourceId', old: 'res-desk', new: 'res-board' },
          { property: 'SomethingNew', old: 'a', new: 'b' },
        ],
      }),
      context,
    );

    expect(lines).toEqual([
      { label: 'Status', text: 'Confirmed → Cancelled' },
      {
        label: 'Start',
        text: 'Mon 19 Oct 2026, 11:00 → Mon 19 Oct 2026, 13:30',
      },
      { label: 'Checked in by', text: 'Selin Kaya' },
      { label: 'Needs a check-in', text: 'No → Yes' },
      { label: 'Resource', text: 'Desk 3-01 → Board Room' },
      { label: 'SomethingNew', text: 'a → b' },
    ]);
  });

  it('says only that a secret was set, replaced, set up or turned off', () => {
    const resource = (changes: AuditEntry['changes']) =>
      changeLines(entry({ entityType: 'Resource', action: 'Updated', changes }), context);

    expect(resource([{ property: 'CheckInCode', old: '***', new: '***' }])).toEqual([
      { label: 'QR code', text: 'replaced' },
    ]);
    expect(resource([{ property: 'DoorScreenTokenHash', old: null, new: '***' }])).toEqual([
      { label: 'Door screen', text: 'set up' },
    ]);
    expect(resource([{ property: 'DoorScreenTokenHash', old: '***', new: null }])).toEqual([
      { label: 'Door screen', text: 'turned off' },
    ]);
    expect(
      changeLines(
        entry({
          entityType: 'User',
          action: 'Created',
          changes: [{ property: 'PasswordHash', old: null, new: '***' }],
        }),
        context,
      ),
    ).toEqual([{ label: 'Password', text: 'set' }]);
  });

  it("says when a former employee's data was erased, and only that their name was there (ADR-0074)", () => {
    const erased = entry({
      entityType: 'User',
      entityId: 'u-gone',
      action: 'Updated',
      resourceId: null,
      label: null,
      changes: [
        { property: 'FirstName', old: '***', new: '***' },
        { property: 'ErasedAt', old: null, new: utc('2026-12-16T09:30') },
      ],
    });
    const withFormerUser = { ...context, people: { ...context.people, 'u-gone': 'Former user' } };

    expect(subject(erased, withFormerUser)).toBe('Former user');
    expect(changeLines(erased, withFormerUser)).toEqual([
      { label: 'First name', text: 'replaced' },
      { label: 'Personal data erased', text: 'Wed 16 Dec 2026, 09:30' },
    ]);
  });

  it('names a lobby screen set up or taken down, and never its link (ADR-0064)', () => {
    const screen = (action: AuditEntry['action'], changes: AuditEntry['changes']) =>
      entry({
        entityType: 'LobbyScreen',
        entityId: 'screen-1',
        resourceId: null,
        label: 'Entrance',
        action,
        changes,
      });
    const created = screen('Created', [
      { property: 'Name', old: null, new: 'Entrance' },
      { property: 'Location', old: null, new: '5th Floor' },
      { property: 'TokenHash', old: null, new: '***' },
      { property: 'CreatedAt', old: null, new: utc('2026-11-26T10:00') },
    ]);

    expect(entityLabel('LobbyScreen')).toBe('Lobby screen');
    expect(subject(created, context)).toBe('Entrance');
    expect(changeLines(created, context)).toEqual([
      { label: 'Name', text: 'Entrance' },
      { label: 'Location', text: '5th Floor' },
      { label: 'Screen link', text: 'set up' },
    ]);
    expect(
      changeLines(screen('Deleted', [{ property: 'TokenHash', old: '***', new: null }]), context),
    ).toEqual([{ label: 'Screen link', text: 'turned off' }]);
  });

  it('names an announcement by its title, with its kind and last moment in words (ADR-0065)', () => {
    const posted = entry({
      entityType: 'Announcement',
      entityId: 'ann-1',
      resourceId: null,
      label: 'Breakfast on Friday',
      changes: [
        { property: 'Title', old: null, new: 'Breakfast on Friday' },
        { property: 'Body', old: null, new: 'Croissants on the 5th floor.' },
        { property: 'Tone', old: null, new: 'Good' },
        { property: 'CreatedAt', old: null, new: utc('2026-11-27T10:00') },
        { property: 'EndsAt', old: null, new: utc('2026-12-04T00:00') },
        { property: 'CreatedByUserId', old: null, new: 'u-ayse' },
      ],
    });

    expect(entityLabel('Announcement')).toBe('Announcement');
    expect(subject(posted, context)).toBe('Breakfast on Friday');
    expect(changeLines(posted, context)).toEqual([
      { label: 'Title', text: 'Breakfast on Friday' },
      { label: 'Text', text: 'Croissants on the 5th floor.' },
      { label: 'Kind', text: 'Good news' },
      { label: 'Shows until', text: 'Fri 4 Dec 2026, 00:00' },
    ]);
  });

  it('names a closed day by its date and why, its date in words (ADR-0071)', () => {
    const closed = entry({
      entityType: 'ClosedDay',
      entityId: 'closed-1',
      resourceId: null,
      label: '2026-10-28 Republic Day Eve',
      changes: [
        { property: 'Date', old: null, new: '2026-10-28' },
        { property: 'Name', old: null, new: 'Republic Day Eve' },
        { property: 'ClosesAt', old: null, new: '13:00:00' },
        { property: 'CreatedByUserId', old: null, new: 'u-ayse' },
        { property: 'CreatedAt', old: null, new: utc('2026-10-19T10:00') },
      ],
    });

    expect(entityLabel('ClosedDay')).toBe('Day the office is closed');
    expect(subject(closed, context)).toBe('Wed 28 Oct 2026 · Republic Day Eve');
    expect(changeLines(closed, context)).toEqual([
      { label: 'Day', text: 'Wed 28 Oct 2026' },
      { label: 'Name', text: 'Republic Day Eve' },
      { label: 'Closes', text: '13:00:00' },
    ]);
  });

  it('leaves out what the subject already says, and what nobody needs to read', () => {
    const created = changeLines(
      entry({
        changes: [
          { property: 'ResourceId', old: null, new: 'res-board' },
          { property: 'Note', old: null, new: 'Sprint planning' },
        ],
      }),
      context,
    );
    const photo = changeLines(
      entry({
        entityType: 'ResourcePhoto',
        action: 'Updated',
        changes: [
          { property: 'UpdatedAt', old: utc('2026-10-18T10:00'), new: utc('2026-10-19T10:00') },
        ],
      }),
      context,
    );

    expect(created).toEqual([{ label: 'Note', text: 'Sprint planning' }]);
    expect(photo).toEqual([]);
  });
});
