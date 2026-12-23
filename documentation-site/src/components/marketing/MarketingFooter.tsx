import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import ArrowIcon from './ArrowIcon';
import BrandLink from './BrandLink';
import PaperCut from './PaperCut';
import {APP_STORE_URL, GITHUB_URL, REDDIT_URL} from './links';
import styles from './MarketingFooter.module.css';

/** The homepage's closing invitation and practical next steps. */
export default function MarketingFooter() {
  return <footer className={styles.footer} aria-labelledby="community-title">
    <div className={styles.community} data-reveal>
      <PaperCut spectrum at="var(--cut)" />
      <div className={styles.inner}>
        <h2 id="community-title">A project you can be part of.</h2>
        <p>Prismedia is built in the open. Explore the source, share how you use your library, or tell us what could work better.</p>
        <div className={styles.actions}>
          <BrandLink href={GITHUB_URL} icon="/img/brands/github.svg" primary hint="Source, development, and issues">View on GitHub</BrandLink>
          <BrandLink href={REDDIT_URL} icon="/img/brands/reddit.svg" hint="Questions, ideas, and conversations">r/Prismedia</BrandLink>
        </div>
      </div>
    </div>
    <div className={styles.foot}>
      <div className={styles.inner}>
        <nav className={styles.resources} aria-label="Footer navigation">
          <div className={styles.brand}><img src={useBaseUrl('/img/logo.svg')} alt="" width={36} height={36} /><span>Prismedia</span></div>
          <div><h3>Start your library</h3><Link to="/docs/getting-started/install">Install with Docker</Link><Link to="/docs/getting-started/organize-folders">Organize your folders</Link><Link to="/docs/getting-started/first-library">Add your first library</Link></div>
          <div><h3>Using Prismedia</h3><Link to="/docs/using/playback">Watch, listen, and read</Link><Link to="/docs/using/requests">Connect your acquisition tools</Link><Link href={`${GITHUB_URL}/blob/main/CHANGELOG.md`}>Read the release notes <ArrowIcon diagonal /></Link></div>
          <div><h3>Native apps</h3><BrandLink href={APP_STORE_URL} icon="/img/brands/app-store.svg" hint="iPhone, iPad & Apple TV">App Store</BrandLink></div>
        </nav>
        <div className={styles.bottom}><span>© {new Date().getFullYear()} Prismedia</span><div><Link to="/support">Support</Link><Link to="/docs/deployment/security">Security</Link><Link to="/privacy">Privacy</Link></div></div>
      </div>
    </div>
  </footer>;
}
