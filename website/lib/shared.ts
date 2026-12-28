import { createGetUrl } from 'fumadocs-core/source';

export const appName = 'zois VPM';
export const docsRoute = '/docs';
export const docsImageRoute = '/og/docs';

export const gitConfig = {
  user: 'gcnwm',
  repo: 'avatar-qol',
  branch: 'main',
};

export const siteUrl = 'https://vpm.zois.me';
export const listingUrl = `${siteUrl}/index.json`;

const getImageUrl = createGetUrl(docsImageRoute);

export function getPageImageUrl(page: { slugs: string[]; locale?: string }) {
  const segments = [...page.slugs, 'image.png'];

  return { segments, url: getImageUrl(segments, page.locale) };
}
