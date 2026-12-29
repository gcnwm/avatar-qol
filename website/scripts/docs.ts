import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import listing from '../listing.json';
import { i18n } from '../lib/i18n';

import { parse } from 'yaml';
import { rcompare, valid } from 'semver';
import { z } from 'zod';

function pageSuffix(lang: string) {
  return (lang === i18n.defaultLanguage ? '' : '.' + lang) + '.mdx';
}

const addRepo = 'vcc://vpm/addRepo?url=' + encodeURIComponent(listing.url);
for (const lang of i18n.languages) {
  const suffix = pageSuffix(lang);
  const template = readFileSync('content/index' + suffix + '.template', 'utf8');
  writeFileSync('content/docs/index' + suffix, template
    .replaceAll('{{addRepo}}', addRepo)
    .replaceAll('{{listingUrl}}', listing.url));
}

const header = z.strictObject({ date: z.iso.date() });
const history = JSON.parse(readFileSync('../versions.json', 'utf8'));
for (const [id, versions] of Object.entries(history)) {
  const pkg = id.split('.').at(-1);
  const dir = 'content/changelog/' + pkg;
  const files = readdirSync(dir).filter(file => file.endsWith('.md'));
  const entries = files.filter(file => valid(file.slice(0, -3))).map(file => {
    const version = file.slice(0, -3);
    if (valid(version) !== version) throw new Error('Invalid release filename: ' + file);
    const raw = readFileSync(dir + '/' + file, 'utf8').replaceAll('\r\n', '\n');
    const match = /^---\n([\s\S]*?)\n---\n([\s\S]*)$/.exec(raw);
    if (!match) throw new Error('Missing frontmatter: ' + file);
    const { date } = header.parse(parse(match[1]));
    const data: Record<string, string> = { date };
    for (const lang of i18n.languages) {
      const translated = version + '.' + lang + '.md';
      const body = files.includes(translated) ? readFileSync(dir + '/' + translated, 'utf8') : match[2];
      if (!body.trim()) throw new Error('Empty release notes: ' + version + ' ' + lang);
      data[lang] = body.trim();
    }
    return { version, data };
  }).sort((a, b) => b.data.date.localeCompare(a.data.date) || rcompare(a.version, b.version));
  for (const file of files) {
    if (!entries.some(({ version }) => file === version + '.md' ||
      i18n.languages.some(lang => lang !== i18n.defaultLanguage && file === version + '.' + lang + '.md'))) {
      throw new Error('Invalid or orphaned release file: ' + file);
    }
  }
  for (const version of Object.keys(versions as object)) {
    if (!entries.some(entry => entry.version === version)) throw new Error('Missing changelog for ' + id + '@' + version);
  }

  // Compile each locale through the normal docs pipeline so search and Markdown use identical text.
  const releases = entries.map(({ version, data }) => ({ version, date: data.date }));
  for (const lang of i18n.languages) {
    const suffix = pageSuffix(lang);
    const header = readFileSync(dir + '/index' + suffix, 'utf8').trim();
    const sections = entries.map(({ version, data }) => {
      const legacy = ['2.0.0', '2.1.0'].includes(version)
        ? '<span className="scroll-mt-28" id="' + version.replaceAll('.', '') + '" />\n\n' : '';
      return '<section>\n\n' + legacy + '## ' + version + ' [#v' + version + ']\n\n' + data[lang] + '\n\n</section>';
    });
    const timeline = '<ChangelogTimeline locale="' + lang + '" releases={' + JSON.stringify(releases) + '}>';
    writeFileSync('content/docs/' + pkg + '/changelog' + suffix,
      [header, timeline, ...sections, '</ChangelogTimeline>\n'].join('\n\n'));
  }
}
