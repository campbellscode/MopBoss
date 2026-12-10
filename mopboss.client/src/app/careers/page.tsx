import { pageMetadata } from '@/lib/metadata';
import { ApplyForm } from '@/components/careers/ApplyForm';
import { site } from '@/content/site';

export function generateMetadata() {
  return pageMetadata('careers', '/careers');
}

/** "Work with Mop Boss": the job application form, with the published phone number. */
export default async function CareersPage() {
  const { business, telHref } = await site();
  return <ApplyForm business={business} telHref={telHref} />;
}
