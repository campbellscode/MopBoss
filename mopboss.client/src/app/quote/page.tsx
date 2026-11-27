import { pageMetadata } from '@/lib/metadata';
import { QuoteFlow } from '@/components/quote/QuoteFlow';
import { site } from '@/content/site';

export function generateMetadata() {
  return pageMetadata('quote', '/quote');
}

/** Published services and contact details; the API re-checks the service on send. */
export default async function QuotePage() {
  const { services, business, telHref } = await site();
  return (
    <QuoteFlow
      services={services.map(({ slug, name, quoteHint, pricing }) => ({
        slug,
        name,
        quoteHint,
        pricing,
      }))}
      business={business}
      telHref={telHref}
    />
  );
}
