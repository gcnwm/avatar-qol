import type { BaseLayoutProps } from 'fumadocs-ui/layouts/shared';
import { uiTranslations } from 'fumadocs-ui/i18n';
import { zhCN } from '@fumadocs/language/zh-cn';
import { ja } from '@fumadocs/language/ja';
import { i18n } from './i18n';
import { appName, gitConfig } from './shared';

export const translations = i18n
  .translations()
  .extend(uiTranslations())
  .preset('zh', zhCN())
  .preset('ja', ja())
  .add({
    en: { displayName: 'English' },
  });

export function Logo() {
  return (
    <svg viewBox="0 0 64 64" width="22" height="22" aria-hidden="true" strokeLinecap="round" strokeLinejoin="round">
      <rect width="64" height="64" rx="14" fill="#2b2d33"/><g transform="translate(6.4 6.4) scale(.8)"><g fill="#ff8f70" fillOpacity=".34" stroke="#fff" strokeWidth="4.2"><rect x="8" y="18" width="38" height="38" rx="8"/></g><g fill="none" stroke="#fff" strokeWidth="4.2"><path d="M20 8h27a9 9 0 0 1 9 9v27"/></g><g fill="none" stroke="#ff8f70" strokeWidth="4.8"><circle cx="27" cy="28" r="3"/><path d="M17 34l10 3 10-3M27 37v6l-6 7M27 43l6 7"/></g></g>
    </svg>
  );
}

export function baseOptions(locale: string): BaseLayoutProps {
  return {
    nav: {
      title: (
        <>
          <Logo />
          <span className="font-semibold">{appName}</span>
        </>
      ),
      url: `/${locale}`,
    },
    githubUrl: `https://github.com/${gitConfig.user}/${gitConfig.repo}`,
  };
}
