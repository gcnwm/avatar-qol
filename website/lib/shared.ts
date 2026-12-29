import listing from '@/listing.json';
import { createGetUrl } from 'fumadocs-core/source';

export const appName = listing.name;
export const docsRoute = '/docs';
export const docsImageRoute = '/og/docs';

export const gitConfig = {
  user: 'gcnwm',
  repo: 'avatar-qol',
  branch: 'main',
};

export const siteUrl = new URL(listing.url).origin;
export const listingUrl = listing.url;

const getImageUrl = createGetUrl(docsImageRoute);

export function getPageImageUrl(page: { slugs: string[]; locale?: string }) {
  const segments = [...page.slugs, 'image.png'];

  return { segments, url: getImageUrl(segments, page.locale) };
}
