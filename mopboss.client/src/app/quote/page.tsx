import { pageMetadata } from '@/lib/metadata';
import { QuoteFlow } from '@/components/quote/QuoteFlow';

export function generateMetadata() {
  return pageMetadata('quote', '/quote');
}

export default function QuotePage() {
  return <QuoteFlow />;
}
