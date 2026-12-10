import { isValidElement, type ReactElement, type ReactNode } from 'react';
import { render } from '@testing-library/react';

/**
 * Resolves async server components (which React's browser renderer can't run) into plain
 * elements, leaving client components (the ones that use hooks) for React to render.
 */
export async function resolveServer(node: ReactNode): Promise<ReactNode> {
  if (Array.isArray(node)) return Promise.all(node.map(resolveServer));
  if (!isValidElement(node)) return node;
  const element = node as ReactElement<Record<string, unknown>>;
  const { type, props } = element;
  if (
    typeof type === 'function' &&
    !(type.prototype as { isReactComponent?: unknown } | undefined)?.isReactComponent
  ) {
    let output: unknown;
    try {
      output = (type as (p: unknown) => unknown)(props);
    } catch {
      // Uses hooks, so it's a client component: keep it, but resolve what the server passed in.
      return {
        ...element,
        props: { ...props, children: await resolveServer(props.children as ReactNode) },
      };
    }
    return resolveServer((output instanceof Promise ? await output : output) as ReactNode);
  }
  if (props && 'children' in props)
    return {
      ...element,
      props: { ...props, children: await resolveServer(props.children as ReactNode) },
    };
  return element;
}

/** render() for trees that include async server components. */
export async function renderServer(ui: ReactNode) {
  return render(<>{await resolveServer(ui)}</>);
}
