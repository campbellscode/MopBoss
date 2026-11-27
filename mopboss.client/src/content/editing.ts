/**
 * Shared by the Command Center editor and the website: how edited words map onto the typed
 * content. Pure functions, no HTML anywhere: headings use *pink words* markers, and rich text
 * allows only paragraphs, **bold**, *italic* and links to the site's own pages, phone or email.
 */
import type { Headline } from '@/components/ui/Type';
import editable from './editable.json';

export type FieldType =
  'text' | 'multiline' | 'heading' | 'rich' | 'email' | 'phone' | 'url' | 'select';
export type FieldDef = {
  path: string;
  label: string;
  type: FieldType;
  max?: number;
  hint?: string;
  options?: string[];
  optionLabels?: string[];
};
export type SectionDef = { id: string; label: string; fields: FieldDef[] };
export type DocumentDef = { label: string; page: string; sections: SectionDef[] };

export const documents = editable.documents as unknown as Record<string, DocumentDef>;
export const fieldsByPath: Record<string, FieldDef> = Object.fromEntries(
  Object.values(documents).flatMap((d) =>
    d.sections.flatMap((s) => s.fields.map((f) => [f.path, f])),
  ),
);

/** Facts (business, Linda, social): an empty value means "not set", so the site hides it. */
export const isFact = (path: string) => /^(business|linda|social)\./.test(path);

// ------------------------------------------------------------------ paths
export function getPath(root: unknown, path: string): unknown {
  return path
    .split('.')
    .reduce<unknown>(
      (node, key) => (node == null ? undefined : (node as Record<string, unknown>)[key]),
      root,
    );
}

export function setPath(root: Record<string, unknown>, path: string, value: unknown): void {
  const keys = path.split('.');
  let node: Record<string, unknown> = root;
  keys.slice(0, -1).forEach((key, i) => {
    if (node[key] == null || typeof node[key] !== 'object')
      node[key] = /^\d+$/.test(keys[i + 1]) ? [] : {};
    node = node[key] as Record<string, unknown>;
  });
  node[keys[keys.length - 1]] = value;
}

// ------------------------------------------------------------------ headings
type Emphasis = Exclude<Headline[number], string>;

/** ['A clean home, ', { accent: 'handled' }, ' like…'] → "A clean home, *handled* like…" */
export function headlineToMarker(h: Headline): string {
  return h
    .map((part) => {
      if (typeof part === 'string') return part;
      const text = 'accent' in part ? part.accent : 'outline' in part ? part.outline : '';
      return `*${text}*`;
    })
    .join('');
}

/** The reverse, keeping the design's emphasis style (pink accent, outline, tone, new line) from the original. */
export function markerToHeadline(text: string, original: Headline): Headline {
  const style = original.find((p): p is Emphasis => typeof p !== 'string');
  const match = /^([\s\S]*?)\*([\s\S]+?)\*([\s\S]*)$/.exec(text);
  if (!match || !style) return [text.replace(/\*/g, '')];
  const [, before, inner, after] = match;
  const emphasis: Emphasis =
    'outline' in style
      ? { ...style, outline: inner }
      : { ...(style as Extract<Emphasis, { accent: string }>), accent: inner };
  return [before, emphasis, after].filter((p) => p !== '') as Headline;
}

// ------------------------------------------------------------------ rich text
export type Inline = { text: string; bold?: boolean; italic?: boolean; href?: string };

export const safeHref = (href: string) =>
  /^\/(?!\/)[A-Za-z0-9/_\-#]*$/.test(href) ||
  /^tel:\+?[0-9]{7,15}$/.test(href) ||
  /^mailto:[^\s@]+@[^\s@]+\.[^\s@]+$/.test(href);

/** Paragraphs separated by blank lines; within them **bold**, *italic*, [text](/page|tel:|mailto:). */
export function parseRich(text: string): Inline[][] {
  return text
    .replace(/\r\n/g, '\n')
    .split(/\n{2,}/)
    .map((p) => p.trim())
    .filter(Boolean)
    .map((p) => {
      const out: Inline[] = [];
      const pattern = /\*\*(.+?)\*\*|\*(.+?)\*|\[([^\]\n]+)\]\(([^)\s]+)\)/g;
      let last = 0;
      for (let m = pattern.exec(p); m; m = pattern.exec(p)) {
        if (m.index > last) out.push({ text: p.slice(last, m.index) });
        if (m[1] !== undefined) out.push({ text: m[1], bold: true });
        else if (m[2] !== undefined) out.push({ text: m[2], italic: true });
        else out.push(safeHref(m[4]) ? { text: m[3], href: m[4] } : { text: m[3] });
        last = m.index + m[0].length;
      }
      if (last < p.length) out.push({ text: p.slice(last) });
      return out;
    });
}

/** Plain words only (for meta descriptions and the like). */
export const richToPlain = (text: string) =>
  parseRich(text)
    .map((p) => p.map((i) => i.text).join(''))
    .join(' ');

// ------------------------------------------------------------------ phone
export function toE164(display: string): string {
  const digits = display.replace(/\D/g, '');
  if (digits.length === 10) return `+1${digits}`;
  return `+${digits}`;
}
