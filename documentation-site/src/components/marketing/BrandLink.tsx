import type {ReactNode} from 'react';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';

/** A service's own icon and a destination on the site's paper button. */
export default function BrandLink({href, icon, children, primary = false, hint}: {href: string; icon: string; children: ReactNode; primary?: boolean; hint?: string}) {
  const recolor = icon.endsWith('.svg') ? {filter: primary ? 'none' : 'invert(1)'} : undefined;
  return <Link href={href} className={`paper-button ${primary ? 'paper-button--primary' : ''}`}>
    <img src={useBaseUrl(icon)} alt="" width={20} height={20} style={recolor} />
    {hint ? <span>{children}<small> {hint}</small></span> : children}
  </Link>;
}
