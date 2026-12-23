import type {CSSProperties} from 'react';
import {Paper} from '../../../../packages/ui-svelte/src/tokens/papers';
import styles from './PaperCut.module.css';

/** Slope of each of the mark's rays off vertical, then on in the same steps. */
const RAYS = [0.3268, 0.5008, 0.7002, 0.9424, 1.26, 1.72];
const KIND = ['var(--entity-deep)', 'var(--entity-accent)', 'var(--entity-mid)', 'color-mix(in srgb, var(--entity-mid) 55%, var(--entity-deep))'];
const SPECTRUM = ['var(--prismedia-surface-1)', ...[Paper.coral, Paper.butter, Paper.green, Paper.sky, Paper.violet].map((paper) => paper.bright)];

/**
 * Sheets cut along the mark's rays, filling a positioned parent behind its content. They take the
 * paper of the kind around them, or the mark's own five papers for something that belongs to no kind.
 */
export default function PaperCut({at = '50%', spectrum = false}: {at?: string; spectrum?: boolean}) {
  const tones = spectrum ? SPECTRUM : KIND;
  return <div className={styles.cut} style={{'--at': at} as CSSProperties} aria-hidden="true">
    {tones.map((tone, sheet) => (
      <div key={tone} className={styles.sheet} style={{'--ray': RAYS[sheet], '--sheet': sheet, '--tone': tone, zIndex: tones.length - sheet} as CSSProperties}><div className={styles.face} /></div>
    ))}
  </div>;
}
