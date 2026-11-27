import { describe, expect, it } from 'vitest';
import options from './quote-options.json';
import { quoteOptions } from './quote';
import { services } from './services';

describe('quote options shared with the API', () => {
  it('lists exactly the built-in services shown on the site, in order, with the same ids', () => {
    expect(options.services).toEqual(
      services.map((s) => ({ key: s.slug, name: s.name, hint: s.quoteHint })),
    );
  });

  it('sends service ids and shows service names', () => {
    expect(quoteOptions.services[0]).toEqual({
      value: 'residential',
      label: 'Residential Cleaning',
      hint: 'The regular reset',
    });
  });

  it('drives every choice the form offers', () => {
    expect(quoteOptions.properties.map((o) => o.value)).toEqual(options.properties);
    expect(quoteOptions.sizes.map((o) => o.value)).toEqual(options.sizes);
    expect(quoteOptions.frequencies.map((o) => o.value)).toEqual(options.frequencies);
  });
});
