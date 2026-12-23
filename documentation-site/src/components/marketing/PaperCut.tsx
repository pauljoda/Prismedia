import type {CSSProperties} from 'react';
import {paperRays, paperTone} from '../../../../packages/ui-svelte/src/composed/paper-rays';
import {Paper} from '../../../../packages/ui-svelte/src/tokens/papers';
import styles from './PaperCut.module.css';

const KIND = ['var(--entity-deep)', ...paperRays(8).map((ray) => paperTone(ray.brightness))];
const SPECTRUM = ['var(--prismedia-surface-1)', ...[Paper.coral, Paper.butter, Paper.green, Paper.sky, Paper.violet].map((paper) => paper.bright)];

/**
 * Sheets opening from a title sheet to the far edge, filling a positioned parent behind its content. They
 * take the paper of the kind around them, or the mark's own five papers for something that belongs to no kind.
 */
export default function PaperCut({at = '50%', spectrum = false}: {at?: string; spectrum?: boolean}) {
  const tones = spectrum ? SPECTRUM : KIND;
  const rays = paperRays(tones.length - 1);
  return <div className={styles.cut} style={{'--at': at, '--steps': rays.length, '--rest': tones.at(-1)} as CSSProperties} aria-hidden="true">
    {rays.map((ray, sheet) => (
      <div key={sheet} className={styles.sheet} style={{'--ray': ray.slope, '--foot-at': ray.foot, '--sheet': sheet, '--tone': tones[sheet], zIndex: rays.length - sheet} as CSSProperties}><div className={styles.face} /></div>
    ))}
  </div>;
}
