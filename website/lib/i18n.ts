import { defineI18n } from 'fumadocs-core/i18n';

// Static export: no proxy runs, so every URL keeps its locale (`/en/docs`, `/zh/docs`).
export const i18n = defineI18n({
  defaultLanguage: 'en',
  languages: ['en', 'zh', 'ja'],
});
