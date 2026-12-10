import { describe, expect, it } from 'vitest';
import { emptyAnswers, firstError, firstName, validate, type ContactAnswers } from './form';

const valid = (over: Partial<ContactAnswers> = {}): ContactAnswers => ({
  ...emptyAnswers(),
  name: 'Dana Smith',
  phone: '(513) 555-0100',
  preferredContact: 'Call',
  location: 'Mason',
  service: 'deep',
  message: 'Three bedrooms, two cats.',
  ...over,
});

describe('validate', () => {
  it('accepts a complete inquiry', () => {
    expect(validate(valid())).toEqual({});
  });

  it('requires a name, a preferred method, a location, a service and a message', () => {
    expect(validate(emptyAnswers())).toEqual({
      name: 'required',
      preferredContact: 'required',
      location: 'location',
      service: 'required',
      message: 'required',
    });
  });

  it('needs a phone number to call or text, and an email address to email', () => {
    expect(validate(valid({ phone: '', preferredContact: 'Call' })).phone).toBe('phone-needed');
    expect(validate(valid({ phone: '', preferredContact: 'Text' })).phone).toBe('phone-needed');
    expect(validate(valid({ preferredContact: 'Email' })).email).toBe('email-needed');
    expect(
      validate(valid({ phone: '', email: 'dana@example.com', preferredContact: 'Email' })),
    ).toEqual({});
  });

  it('checks the format of whatever contact details were typed, needed or not', () => {
    expect(validate(valid({ email: 'dana@' })).email).toBe('email-format');
    expect(validate(valid({ phone: '555-0100' })).phone).toBe('phone-format');
    expect(validate(valid({ phone: '1'.repeat(16) })).phone).toBe('phone-format');
  });

  it('accepts a city or a ZIP code, but not punctuation alone', () => {
    expect(validate(valid({ location: '45040' }))).toEqual({});
    expect(validate(valid({ location: 'West Chester' }))).toEqual({});
    expect(validate(valid({ location: ' - ' })).location).toBe('location');
    expect(validate(valid({ location: 'A' })).location).toBe('location');
  });

  it('refuses line breaks in one-line fields but allows them in the message', () => {
    expect(validate(valid({ name: 'Dana\r\nBcc: x@evil.test' })).name).toBe('invalid');
    expect(validate(valid({ message: 'Line one\nLine two' }))).toEqual({});
  });

  it('accepts Other / Not sure as the service', () => {
    expect(validate(valid({ service: 'not-sure' }))).toEqual({});
  });
});

describe('helpers', () => {
  it('finds the first problem in form order', () => {
    expect(firstError(validate(valid({ message: '', phone: '' })))).toBe('phone');
    expect(firstError({})).toBeNull();
  });

  it('uses the first name, or a fallback', () => {
    expect(firstName('  Dana  Smith ', 'boss')).toBe('Dana');
    expect(firstName('   ', 'boss')).toBe('boss');
  });
});
