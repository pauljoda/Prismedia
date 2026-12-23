import {useEffect, type ReactNode} from 'react';
import Link from '@docusaurus/Link';
import useBaseUrl from '@docusaurus/useBaseUrl';
import {useLocation} from '@docusaurus/router';
import Layout from '@theme/Layout';
import ArrowIcon from '../components/marketing/ArrowIcon';
import BrandLink from '../components/marketing/BrandLink';
import KindSheets from '../components/marketing/KindSheets';
import PaperCut from '../components/marketing/PaperCut';
import PlatformShowcase from '../components/marketing/PlatformShowcase';
import ProductScreenshot from '../components/marketing/ProductScreenshot';
import MarketingFooter from '../components/marketing/MarketingFooter';
import {APP_STORE_URL, GITHUB_URL} from '../components/marketing/links';
import {ENTITY_KIND, familyStyle, type EntityKindCode} from '../components/marketing/media-families';
import styles from './index.module.css';
import {SITE_URL, SITE_DESCRIPTION, SOCIAL_IMAGE_PATH} from '../../site-metadata';

const TITLE = 'Self-hosted media library';
const PRODUCT_SCHEMA = {
  '@context': 'https://schema.org',
  '@graph': [
    {
      '@type': 'WebSite',
      '@id': `${SITE_URL}#website`,
      name: 'Prismedia',
      url: SITE_URL,
      description: SITE_DESCRIPTION,
      inLanguage: 'en',
      about: {'@id': `${SITE_URL}#software`},
    },
    {
      '@type': 'SoftwareApplication',
      '@id': `${SITE_URL}#software`,
      name: 'Prismedia',
      applicationCategory: 'MultimediaApplication',
      operatingSystem: 'Web, iOS, iPadOS, tvOS',
      description: SITE_DESCRIPTION,
      url: SITE_URL,
      image: new URL(SOCIAL_IMAGE_PATH, SITE_URL).href,
      softwareRequirements: 'A self-hosted Prismedia server; Docker for server installation',
      license: `${GITHUB_URL}/blob/main/LICENSE`,
      isAccessibleForFree: true,
      sameAs: [GITHUB_URL, APP_STORE_URL],
    },
  ],
};
const SECTION_IDS = new Set(['product', 'workflow', 'experiences', 'platforms', 'self-hosting']);

// Preserve existing links from the documentation navigation and published material.
function SectionRoute() {
  const location = useLocation();
  const homeUrl = useBaseUrl('/');
  useEffect(() => {
    const section = new URLSearchParams(location.search).get('section');
    if (!section || !SECTION_IDS.has(section)) return;
    const frame = window.requestAnimationFrame(() => {
      document.getElementById(section)?.scrollIntoView();
      window.history.replaceState(window.history.state, '', `${homeUrl}#${section}`);
    });
    return () => window.cancelAnimationFrame(frame);
  }, [homeUrl, location.search]);
  return null;
}

function Phone({src, alt, className = ''}: {src: string; alt: string; className?: string}) {
  return <figure className={`${styles.phone} ${className}`}><ProductScreenshot src={src} alt={alt} width={1206} height={2622} sizes="(max-width: 760px) 34vw, 240px" /></figure>;
}

function More({to, children}: {to: string; children: ReactNode}) {
  return <Link className={styles.more} to={to}>{children} <ArrowIcon /></Link>;
}

function Hero() {
  return <header className={styles.hero}>
    <div className={styles.heroSheet}>
      <PaperCut spectrum at="var(--cut)" />
      <div className={styles.wrap}>
        <h1>A clear home for all your media.</h1>
        <p className={styles.lede}>Find, organize, and enjoy your movies, music, and books. Run Prismedia on your own server, then connect from the web or native Apple apps.</p>
        <div className={styles.actions}>
          <Link className="paper-button paper-button--primary" to="/docs/getting-started/install">Read the setup guide <ArrowIcon /></Link>
          <BrandLink href={GITHUB_URL} icon="/img/brands/github.svg">View on GitHub</BrandLink>
          <BrandLink href={APP_STORE_URL} icon="/img/brands/app-store.svg">App Store</BrandLink>
        </div>
      </div>
    </div>
    <div className={`${styles.wrap} ${styles.showcase}`}><PlatformShowcase /></div>
  </header>;
}

function Kinds() {
  return <section id="product" className={`${styles.wrap} ${styles.section}`} aria-labelledby="kinds-title">
    <h2 id="kinds-title">Different media.<br />A shared foundation.</h2>
    <p className={styles.bodyCopy}>Every item keeps its identity, files, people, and history together, whatever kind of media it is. Each kind has its own color, from the sidebar to the page you open.</p>
    <KindSheets />
  </section>;
}

function Experience({kind, title, label, copy, link, to, image, alt, height = 1800, wide = false}: {kind: EntityKindCode; title: string; label: string; copy: string; link: string; to: string; image: string; alt: string; height?: number; wide?: boolean}) {
  return <article className={`${styles.experience} ${wide ? styles.wide : ''}`} style={familyStyle(kind)} data-reveal>
    <PaperCut at="var(--cut)" />
    <div className={styles.experienceCopy}>
      <p className={styles.kindLabel}>{label}</p>
      <h3>{title}</h3>
      <p>{copy}</p>
      <More to={to}>{link}</More>
    </div>
    <figure className={styles.screen}><ProductScreenshot src={`/img/showcase/${image}.webp`} alt={alt} width={2880} height={height} sizes={wide ? '(max-width: 900px) calc(100vw - 64px), 700px' : '(max-width: 900px) calc(100vw - 64px), 540px'} /></figure>
  </article>;
}

function Experiences() {
  return <section id="experiences" className={`${styles.wrap} ${styles.section}`} aria-labelledby="experiences-title">
    <h2 id="experiences-title">A library is also how you spend time in it.</h2>
    <div className={styles.experiences}>
      <Experience wide kind={ENTITY_KIND.movie} label="Movies & series" title="Sit down with a film. Stay for the next episode." copy="Artwork and details help you find something to watch. Subtitles, playback controls, and your place in the story stay close at hand." link="Explore video playback" to="/docs/using/playback" image="web-playback-live" height={1620} alt="A film paused in the Prismedia web player, with subtitles, seek controls, and playback settings" />
      <Experience kind={ENTITY_KIND.book} label="Books, comics & audiobooks" title="The same book. Two ways into it." copy="Adjust the type and page, or listen to the audiobook. Text and audio stay on one book page." link="Explore reading and listening" to="/docs/library/books" image="web-book-live" alt="A book in Prismedia with Read and Listen side by side above its chapters" />
      <Experience kind={ENTITY_KIND.audio} label="Artists, albums & tracks" title="Put something on. Let it play." copy="Browse your albums, build a queue, and keep listening as you move through the library." link="Explore your music library" to="/docs/library/audio" image="web-album-live" alt="An album in Prismedia with its track list and the music player along the bottom" />
      <Experience wide kind={ENTITY_KIND.gallery} label="Photos, images & galleries" title="Bring your images, too." copy="Add individual images or a folder of photos as a gallery. Browse them with people and tags, alongside the rest of your media." link="Organize images and galleries" to="/docs/library/images-galleries" image="web-gallery-live" alt="A gallery of images open in Prismedia" />
    </div>
  </section>;
}

function Workflow() {
  const steps = [
    ['1', 'Start with your files', 'Add a media folder and let Prismedia scan it into your library. Begin with a few titles; add the rest when you are ready.'],
    ['2', 'Give each item its details', 'Review metadata and artwork from your chosen providers. People, series, and collections connect the library.'],
    ['3', 'Make yourself at home', 'Watch a film, put on an album, or open a book. Return to the things you are enjoying with personal progress.'],
  ];
  return <section id="workflow" className={`${styles.wrap} ${styles.section}`} aria-labelledby="workflow-title">
    <h2 id="workflow-title">From a folder to your library.</h2>
    <ol className={styles.steps}>{steps.map(([number, title, copy]) => <li key={number}><span className={styles.number} aria-hidden="true">{number}</span><h3>{title}</h3><p>{copy}</p></li>)}</ol>
    <More to="/docs/getting-started/first-library">Walk through your first library</More>
  </section>;
}

function Acquisition() {
  const steps = [
    ['Find a title', 'Your metadata providers'],
    ['Choose a release', 'Prowlarr, Torznab, or Newznab'],
    ['Follow the download', 'qBittorrent, Transmission, or SABnzbd'],
    ['Open it in your library', 'Prismedia verifies and imports the files'],
  ];
  return <section className={`${styles.wrap} ${styles.section} ${styles.split}`} aria-labelledby="acquisition-title">
    <div><h2 id="acquisition-title">From finding it to having it here.</h2><p className={styles.bodyCopy}>Connect the indexers and download clients you already use. Search through metadata providers, review a release, and follow it into the library. The item's identity and history stay together all the way.</p><More to="/docs/using/requests">Understand requests and acquisition</More></div>
    <ol className={`${styles.sheet} ${styles.flow}`}>{steps.map(([title, detail], index) => <li key={title}><span className={styles.number} aria-hidden="true">{index + 1}</span><div><h3>{title}</h3><p>{detail}</p></div></li>)}</ol>
  </section>;
}

function Platforms() {
  return <section id="platforms" className={`${styles.wrap} ${styles.section}`} aria-labelledby="platforms-title">
    <div className={styles.platforms}>
      <div>
        <h2 id="platforms-title">One collection.<br />At home on every screen.</h2>
        <p className={styles.bodyCopy}>The web app adapts from desktop to phone and manages everything. The native apps connect to the same server and account.</p>
        <dl className={styles.platformList}>
          <div><dt>Web</dt><dd>Browse and enjoy your media, manage files, identify titles, and follow background work.</dd></div>
          <div><dt>iPhone &amp; iPad</dt><dd>Native browsing, playback, reading, and listening, with controls shaped for touch.</dd></div>
          <div><dt>Apple TV</dt><dd>A focus-based interface and native video player for the biggest screen in the house.</dd></div>
        </dl>
        <BrandLink href={APP_STORE_URL} icon="/img/brands/app-store.svg" hint="iPhone, iPad & Apple TV">Download on the App Store</BrandLink>
        <p className={styles.note}>Native apps need a reachable Prismedia server and your account.</p>
      </div>
      <div className={styles.devices}>
        <figure className={styles.tablet}><ProductScreenshot src="/img/showcase/ipados-movies-live.webp" alt="Browse a movie collection in the native iPad app" width={2752} height={2064} sizes="(max-width: 900px) calc(100vw - 48px), 600px" /></figure>
        <Phone className={styles.devicePhone} src="/img/showcase/ios-book-live.webp" alt="A book in the native iPhone app with buttons to resume reading, listening, or both" />
      </div>
    </div>
  </section>;
}

function FounderStory() {
  return <section className={`${styles.wrap} ${styles.section}`} aria-labelledby="founder-title">
    <div className={styles.letter}>
      <h2 id="founder-title">The same work, in too many places.</h2>
      <div>
        <p className={styles.storyLead}>“I kept finding the same pattern: discover something, identify it, bring it into the library, then enjoy it.”</p>
        <p>Movies and TV made that pattern familiar. As I added music and books, I found myself maintaining separate tools that repeated much of the same work. I wanted one place to manage the collection, with an interface that felt considered on every screen.</p>
        <p>That became Prismedia. Each item is an <strong>Entity</strong>: its identity, files, relationships, and history stay together. The shared foundation gives each medium room for its own experience.</p>
        <p className={styles.signature}>Paul <span>Creator of Prismedia</span></p>
      </div>
    </div>
  </section>;
}

function SelfHosting() {
  return <section id="self-hosting" className={`${styles.wrap} ${styles.section} ${styles.split}`} aria-labelledby="hosting-title">
    <div><h2 id="hosting-title">Start with the collection you already have.</h2><p className={styles.bodyCopy}>Run Prismedia with Docker, make your media folders accessible, and add your first watched root. The guide explains which path to enter and what each folder becomes.</p><div className={styles.actions}><Link className="paper-button paper-button--primary" to="/docs/getting-started/install">Set up Prismedia <ArrowIcon /></Link><Link className="paper-button" to="/docs/getting-started/organize-folders">Understand your folders</Link></div></div>
    <figure className={`${styles.sheet} ${styles.folders}`}><pre><code>{`/media/
├── movies/
├── tv/
├── music/
├── books/
├── comics/
└── images/`}</code></pre><figcaption>Add each media folder as a watched root. Start with the kinds of media you have.</figcaption></figure>
  </section>;
}

export default function Home(): ReactNode {
  return <Layout title={TITLE} description={SITE_DESCRIPTION} noFooter>
    <script type="application/ld+json" dangerouslySetInnerHTML={{__html: JSON.stringify(PRODUCT_SCHEMA)}} />
    <SectionRoute />
    <div className={styles.page}>
      <main><Hero /><Kinds /><Experiences /><Workflow /><Acquisition /><Platforms /><FounderStory /><SelfHosting /></main>
      <MarketingFooter />
    </div>
  </Layout>;
}
