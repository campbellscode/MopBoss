import { pageMetadata } from '@/lib/metadata';
import { ContactForm } from '@/components/contact/ContactForm';
import { site } from '@/content/site';

export function generateMetadata() {
  return pageMetadata('contact', '/contact');
}

/** Published services, contact details and "How it works" steps; the API re-checks the service on send. */
export default async function ContactPage() {
  const { services, business, telHref, home } = await site();
  return (
    <ContactForm
      services={services.map(({ slug, name }) => ({ slug, name }))}
      business={business}
      telHref={telHref}
      steps={home.process.steps.map((s) => ({ title: s.title, body: s.body.desktop }))}
    />
  );
}
