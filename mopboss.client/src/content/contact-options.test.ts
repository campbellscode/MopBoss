import { describe, expect, it } from 'vitest';
import options from './contact-options.json';
import { serviceChoices } from './contact';
import { services } from './services';

describe('contact options shared with the API', () => {
  it('lists exactly the built-in services shown on the site, in order, with the same ids', () => {
    expect(options.services).toEqual(
      services.map((s) => ({ key: s.slug, name: s.name, hint: s.quoteHint })),
    );
  });

  it('carries services only: nothing about home size, schedule or price', () => {
    expect(Object.keys(options).sort()).toEqual(['$comment', 'services']);
  });

  it('sends service ids, shows names, and always offers Other / Not sure last', () => {
    const choices = serviceChoices(services);
    expect(choices[0]).toEqual({ value: 'residential', label: 'Residential Cleaning' });
    expect(choices.at(-1)).toEqual({ value: 'not-sure', label: 'Other / Not sure' });
    expect(choices).toHaveLength(services.length + 1);
  });
});
