import { source } from '@/lib/source';
import { createFromSource } from 'fumadocs-core/search/server';

export const revalidate = false;

// The default `multilingual` tokenizer segments Chinese as well as English.
export const { staticGET: GET } = createFromSource(source);
