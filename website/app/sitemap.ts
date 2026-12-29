import type { MetadataRoute } from 'next';
import { pageAlternates, source } from '@/lib/source';

export const dynamic = 'force-static';

export default function sitemap(): MetadataRoute.Sitemap {
  return source.getPages().map(page => {
    const { canonical, languages } = pageAlternates(page);
    return { url: canonical, alternates: { languages } };
  });
}
