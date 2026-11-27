import { parseRich } from '@/content/editing';

/**
 * Linda's formatted text: paragraphs, bold, italic and links to the site's own pages, a phone
 * number or an email address. Rendered as React elements; there is never any raw HTML.
 */
export function RichText({ text, className }: { text: string; className?: string }) {
  return (
    <>
      {parseRich(text).map((paragraph, i) => (
        <p key={i} className={className}>
          {paragraph.map((part, j) => {
            let node: React.ReactNode = part.text;
            if (part.bold) node = <strong>{node}</strong>;
            if (part.italic) node = <em>{node}</em>;
            if (part.href) node = <a href={part.href}>{node}</a>;
            return <span key={j}>{node}</span>;
          })}
        </p>
      ))}
    </>
  );
}
