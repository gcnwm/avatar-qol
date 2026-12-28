import { readFile } from 'node:fs/promises';
import { appName, listingUrl } from '@/lib/shared';

export const dynamic = 'force-static';

// The VPM listing: every version that ../versions.json records as released.
export async function GET() {
  const history: Record<string, Record<string, unknown>> = JSON.parse(await readFile('../versions.json', 'utf8'));
  const packages = Object.fromEntries(Object.entries(history).map(([id, versions]) => [id, { versions }]));

  return Response.json({ name: appName, id: 'me.zois.vpm', url: listingUrl, packages });
}
