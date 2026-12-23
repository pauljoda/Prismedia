import type {CSSProperties} from 'react';
import Link from '@docusaurus/Link';
import {MEDIA_FAMILIES} from './media-families';
import styles from './KindSheets.module.css';

/** The mark's rays, and the order a kind's papers show between them. */
const RAYS = [0.3268, 0.5008, 0.7002, 0.9424];
const TONES = ['var(--entity-deep)', 'var(--entity-accent)', 'color-mix(in srgb, var(--entity-accent) 62%, var(--entity-deep))', 'var(--entity-mid)'];
const PIVOT = {x: 4, y: 112};
const SHEETS = RAYS.map((ray, index) => ({
  tone: TONES[index],
  path: `M-60 -60H${PIVOT.x + (PIVOT.y + 60) * ray}L${PIVOT.x - 60 * ray} ${PIVOT.y + 60}H-60Z`,
})).reverse();

/** One sheet per kind of media, drawn the way the app stands in for missing artwork. */
export default function KindSheets() {
  return <ul className={styles.kinds}>
    {MEDIA_FAMILIES.map((family, index) => <li key={family.kind} style={{...family.style, '--place': index} as CSSProperties}>
      <Link to={family.href} className={styles.kind} aria-label={`${family.label}: ${family.detail}`}>
        <svg viewBox="0 0 160 100" preserveAspectRatio="xMinYMax slice" aria-hidden="true" focusable="false">
          {SHEETS.map((sheet) => <path key={sheet.path} d={sheet.path} fill={sheet.tone} />)}
        </svg>
        <span className={styles.plate}><strong>{family.label}</strong><span>{family.detail}</span></span>
      </Link>
    </li>)}
  </ul>;
}
