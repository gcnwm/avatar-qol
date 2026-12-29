import { llms, loader } from 'fumadocs-core/source';
import { docsRoute, siteUrl } from './shared';
import { i18n } from './i18n';
import { defineDocs } from 'fumadocs-mdx/macro';
import { metaSchema, pageSchema } from 'fumadocs-core/source/schema';

const docs = defineDocs({
  dir: 'content/docs',
  docs: {
    schema: pageSchema,
  },
  meta: {
    schema: metaSchema,
  },
});

// See https://fumadocs.dev/docs/headless/source-api for more info
export const source = loader(docs.toFumadocsSource(), {
  baseUrl: docsRoute,
  i18n,
  plugins: [],
});

async function markdown(page: ReturnType<typeof source.getPages>[number]) {
  const text = await page.data.getText('processed');
  if (page.slugs.at(-1) !== 'changelog') return text;
  // Omit timeline layout and legacy fragment targets from the copyable document.
  return text.replace(/^<\/?(?:ChangelogTimeline|section|span)\b[^>]*>\s*/gm, '').trim();
}

export const docsLlms = llms(source, {
  renderPage: async (page) => `# ${page.data.title} (${page.url})

${await markdown(page)}`,
  // link to the files under `/llms.mdx`
  renderUrl: (item) => (/^\/.*\.(md|txt)$/.test(item.url) ? `/llms.mdx${item.url}` : item.url),
});

export function pageAlternates(page: ReturnType<typeof source.getPages>[number]) {
  const languages = Object.fromEntries(i18n.languages.map(lang => {
    const translated = source.getPage(page.slugs, lang);
    if (!translated) throw new Error('Missing ' + lang + ' translation of ' + page.url);
    return [lang, siteUrl + translated.url + '/'];
  }));
  return { canonical: siteUrl + page.url + '/', languages };
}
