import { valid } from 'semver';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { i18n } from '../lib/i18n';
import listing from '../listing.json';

const read = (path: string) => readFileSync(path, 'utf8');
const history = JSON.parse(read('../versions.json'));
const feed = JSON.parse(read('out/index.json'));
const { packages, ...metadata } = feed;
assert.deepEqual(metadata, listing);
assert.deepEqual(Object.keys(packages).sort(), Object.keys(history).sort());
for (const id of Object.keys(history)) assert.deepEqual(packages[id].versions, history[id]);

const origin = new URL(listing.url).origin;
const sitemap = read('out/sitemap.xml');
const search = JSON.parse(read('out/api/search'));
const indexed = new Set(search.internalDocumentIDStore.internalIdToId);
assert(read('out/robots.txt').includes(origin + '/sitemap.xml'));
const docs = readdirSync('content/docs', { recursive: true, encoding: 'utf8' })
  .map(file => file.replaceAll('\\', '/')).filter(file => /(?:\.mdx|meta(?:\.\w+)?\.json)$/.test(file));
const paths = new Set<string>();
for (const file of docs) {
  const base = file.replace(/\.[^.\/]+(?=\.(mdx|json)$)/, '');
  for (const lang of i18n.languages) {
    const localized = lang === i18n.defaultLanguage ? base : base.replace(/\.(mdx|json)$/, '.' + lang + '.$1');
    assert(docs.includes(localized), 'Missing translation: ' + localized);
  }
  if (base.endsWith('.mdx')) {
    const slug = base.slice(0, -4).split('/');
    if (slug.at(-1) === 'index') slug.pop();
    paths.add(['', 'docs', ...slug, ''].join('/'));
  }
}

assert.equal(sitemap.match(/<loc>/g)?.length, paths.size * i18n.languages.length);
const targets = new Set<string>();
for (const path of paths) {
  assert(read('out' + path + 'index.html').includes('location.replace'), path);
  for (const lang of i18n.languages) {
    const url = '/' + lang + path;
    const html = read('out' + url + 'index.html');
    const markdown = read('out/llms.mdx' + url.slice(0, -1) + '.md');
    assert(markdown.includes(url.slice(0, -1)) && !markdown.includes('????'), url);
    assert(indexed.has(lang + ':' + url.slice(0, -1)), 'Missing search page: ' + url);
    assert(sitemap.includes('<loc>' + origin + url + '</loc>'), url);
    assert(html.includes('rel="canonical" href="' + origin + url + '"'), url);
    for (const other of i18n.languages) {
      assert(html.includes('hrefLang="' + other + '" href="' + origin + '/' + other + path + '"'), url);
    }
    for (const [, href] of html.matchAll(/<a\b[^>]*?\shref="([^"]+)"/g)) {
      const link = new URL(href, origin + url);
      if (link.origin === origin && link.pathname.includes('/docs')) targets.add(link.pathname + link.hash);
    }
    if (path === '/docs/') {
      for (const text of ['vrc-get repo add ' + listing.url, 'vcc://vpm/addRepo?url=' + encodeURIComponent(listing.url)]) {
        assert(markdown.includes(text), text);
      }
    }
    if (path.endsWith('/changelog/')) {
      assert(!markdown.includes('<ChangelogTimeline'), url);
      const entries = readdirSync('content/changelog/' + path.split('/')[2]).filter(file => file.endsWith('.md') && valid(file.slice(0, -3)));
      assert.equal(html.match(/<time\b/g)?.length, entries.length, url);
      for (const file of entries) {
        const version = file.slice(0, -3);
        assert(html.includes('id="v' + version + '"') && markdown.includes('## ' + version + ' '), url + version);
      }
      const pkg = Object.values(history).find(versions =>
        Object.values(versions as Record<string, { changelogUrl: string }>).some(v => v.changelogUrl === origin + path));
      assert(pkg, url);
      for (const version of Object.keys(pkg)) {
        assert(entries.includes(version + '.md'), url + version);
      }
    }
  }
}
for (const target of targets) {
  const [path, hash] = target.split('#');
  const html = read('out' + path.replace(/\/?$/, '/') + 'index.html');
  if (hash) assert(html.includes('id="' + decodeURIComponent(hash) + '"'), target);
}
console.log('Verified', paths.size * i18n.languages.length, 'pages and', targets.size, 'local link targets.');
