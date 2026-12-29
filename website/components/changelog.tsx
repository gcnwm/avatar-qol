import type { ChangelogEntry } from '@fumadocs/changelog';
import { Children, isValidElement, type ReactNode } from 'react';

export interface ChangelogTimelineEntry extends ChangelogEntry {
  /** rendered content, replaces `content` */
  body?: ReactNode;
}

export function ChangelogTimeline({ releases, locale, children }: {
  releases: { version: string; date: string }[];
  locale: string;
  children: ReactNode;
}) {
  const bodies = Children.toArray(children).filter(isValidElement);
  if (bodies.length !== releases.length) throw new Error('Missing release body');
  const entries: ChangelogTimelineEntry[] = releases.map(({ version, date }, i) => ({
    id: 'v' + version,
    title: version,
    date: new Date(date),
    body: bodies[i],
  }));
  const monthFormat = new Intl.DateTimeFormat(locale, { month: 'long', year: 'numeric', timeZone: 'UTC' });
  const dayFormat = new Intl.DateTimeFormat(locale, { month: 'short', day: 'numeric', timeZone: 'UTC' });
  const months = new Map<string, ChangelogTimelineEntry[]>();
  for (const entry of [...entries].sort((a, b) => b.date.getTime() - a.date.getTime())) {
    const month = monthFormat.format(entry.date);
    const items = months.get(month);
    if (items) items.push(entry);
    else months.set(month, [entry]);
  }

  return (
    <div className="not-prose flex flex-col gap-8">
      {Array.from(months, ([month, items]) => (
        <section key={month}>
          <h2 className="sticky top-14 z-1 bg-fd-background/80 py-4 text-sm font-medium text-fd-muted-foreground backdrop-blur-sm">
            {month}
          </h2>
          <ol className="ms-3 border-s ps-6">
            {items.map((entry) => (
              <ChangelogItem key={entry.id} entry={entry} dayFormat={dayFormat} />
            ))}
          </ol>
        </section>
      ))}
    </div>
  );
}

function ChangelogItem({ entry, dayFormat }: { entry: ChangelogTimelineEntry; dayFormat: Intl.DateTimeFormat }) {
  return (
    <li className="scroll-mt-28 pb-10 last:pb-0">
      <div className="mb-2 flex flex-wrap items-center gap-1.5">
        <time
          dateTime={entry.date.toISOString()}
          className="relative pe-2 text-xs font-medium text-fd-primary tabular-nums"
        >
          <span className="absolute -start-6 top-1/2 size-2 -translate-x-1/2 -translate-y-1/2 rounded-full bg-fd-primary rtl:translate-x-1/2" />
          {dayFormat.format(entry.date)}
        </time>
      </div>
      <div className="prose prose-sm">
        {entry.body}
      </div>
    </li>
  );
}
