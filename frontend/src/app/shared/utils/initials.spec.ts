import { initialsOf } from './initials';

describe('initialsOf', () => {
  it('takes the first and last names, in the language capitals', () => {
    expect(initialsOf('Ayşe Yılmaz', 'tr')).toBe('AY');
    expect(initialsOf('ilker  can  demir', 'tr')).toBe('İD');
    expect(initialsOf('Cher', 'en')).toBe('C');
    expect(initialsOf('  ', 'en')).toBe('?');
  });
});
