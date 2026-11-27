import { Founder } from '@/components/home/Founder';
import { Hero } from '@/components/home/Hero';
import homeStyles from '@/components/home/Home.module.css';
import { HowItWorks } from '@/components/home/HowItWorks';
import { Marquee } from '@/components/home/Marquee';
import { RevealSection } from '@/components/home/RevealSection';
import { ServicesMenu } from '@/components/home/ServicesMenu';
import { Trust } from '@/components/home/Trust';
import { Value } from '@/components/home/Value';
import { Why } from '@/components/home/Why';
import { PageShell } from '@/components/layout/PageShell';
import { CtaBand } from '@/components/sections/CtaBand';
import { site } from '@/content/site';
import logo from '@/assets/brand/mopboss-logo.png';
import { siteUrl } from '@/content/seo';
import type { Metadata } from 'next';
import { jsonLdString, localBusinessJsonLd } from '@/lib/structuredData';

/** Linda's published homepage title and description (Search & sharing). */
export async function generateMetadata(): Promise<Metadata> {
  const { seo } = await site();
  return {
    title: { absolute: seo.home.title },
    description: seo.home.description,
    openGraph: {
      type: 'website',
      siteName: seo.siteName,
      locale: 'en_US',
      title: seo.home.title,
      description: seo.home.description,
      url: '/',
    },
  };
}

export default async function HomePage() {
  const { home } = await site();
  const jsonLd = await localBusinessJsonLd(`${siteUrl}${logo.src}`);
  return (
    <PageShell page="home">
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{
          __html: jsonLdString(jsonLd),
        }}
      />
      <div className={homeStyles.home}>
        <Hero />
        <Marquee />
        <Value />
        <ServicesMenu />
        <RevealSection />
        <Why />
        <Founder />
        <HowItWorks />
        <Trust />
        <CtaBand variant="home" heading={home.cta.heading} body={home.cta.body} />
      </div>
    </PageShell>
  );
}
