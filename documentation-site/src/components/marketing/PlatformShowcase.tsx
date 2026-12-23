import useBaseUrl from '@docusaurus/useBaseUrl';
import ProductScreenshot from './ProductScreenshot';
import styles from './PlatformShowcase.module.css';

function Screen({src, alt, width, height, className, sizes, priority = false}: {src: string; alt: string; width: number; height: number; className: string; sizes: string; priority?: boolean}) {
  const url = useBaseUrl(`/img/showcase/${src}`);
  return <figure className={className}>
    <a href={url} target="_blank" rel="noopener noreferrer" aria-label={`${alt}. Open full-size screenshot`}>
      <ProductScreenshot src={`/img/showcase/${src}`} alt={alt} width={width} height={height} sizes={sizes} eager priority={priority} />
    </a>
  </figure>;
}

/** The web app on a desktop and a phone, with full-resolution images one tap away. */
export default function PlatformShowcase() {
  return <div className={styles.showcase} aria-label="Prismedia on a desktop and a phone">
    <Screen src="web-movies-live.webp" alt="Browse a movie collection in the Prismedia web app" width={2880} height={1800} className={styles.web} sizes="(max-width: 760px) calc(100vw - 32px), (max-width: 1232px) calc(100vw - 96px), 1120px" priority />
    <Screen src="web-phone-live.webp" alt="Open a film in Prismedia on a phone" width={1170} height={2532} className={styles.phone} sizes="(max-width: 760px) 30vw, 248px" />
  </div>;
}
