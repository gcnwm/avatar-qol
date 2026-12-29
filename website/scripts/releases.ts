import { valid } from 'semver';
import { i18n } from '../lib/i18n';

// A suffix such as .ja also parses as another prerelease identifier.
export function isReleaseFile(file: string) {
  if (!file.endsWith('.md') || i18n.languages.some(lang => file.endsWith('.' + lang + '.md'))) return false;
  const version = file.slice(0, -3);
  return valid(version) === version;
}
