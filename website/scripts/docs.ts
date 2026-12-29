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

const schema = z.strictObject({
  date: z.iso.date(),
  ...Object.fromEntries(i18n.languages.map(lang => [lang, z.string().trim().min(1)])),
});
const history = JSON.parse(readFileSync('../versions.json', 'utf8'));
for (const [id, versions] of Object.entries(history)) {
  const pkg = id.split('.').at(-1);
  const dir = 'content/changelog/' + pkg;
  const entries = readdirSync(dir).filter(file => file.endsWith('.yaml')).map(file => {
    const version = file.slice(0, -5);
    if (valid(version) !== version) throw new Error('Invalid release filename: ' + file);
    const result = schema.safeParse(parse(readFileSync(dir + '/' + file, 'utf8')));
    if (!result.success) throw new Error(file + ': ' + result.error.message);
    return { version, data: result.data as Record<string, string> };
  }).sort((a, b) => b.data.date.localeCompare(a.data.date) || rcompare(a.version, b.version));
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
