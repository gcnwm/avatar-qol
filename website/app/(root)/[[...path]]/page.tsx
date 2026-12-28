import { i18n } from '@/lib/i18n';
import { source } from '@/lib/source';

export const dynamicParams = false;

// `/docs/...` without a language is what package.json links to: released versions can't change it.
export function generateStaticParams() {
  return [{ path: [] }, ...source.getPages(i18n.defaultLanguage).map((page) => ({ path: ['docs', ...page.slugs] }))];
}

export default async function LanguageRedirect({ params }: { params: Promise<{ path?: string[] }> }) {
  const { path = ['docs'] } = await params;
  const rest = path.join('/');
  const fallback = `/${i18n.defaultLanguage}/${rest}/`;
  const script = `const known=${JSON.stringify(i18n.languages)};const wanted=(navigator.languages||[navigator.language]).map(l=>l.slice(0,2).toLowerCase()).find(l=>known.includes(l))||'${i18n.defaultLanguage}';location.replace('/'+wanted+'/${rest}/'+location.search+location.hash)`;

  return (
    <>
      <script dangerouslySetInnerHTML={{ __html: script }} />
      <noscript>
        <meta httpEquiv="refresh" content={`0; url=${fallback}`} />
      </noscript>
      <a href={fallback}>zois VPM</a>
    </>
  );
}