# vpm.zois.me

Docs and VPM listing of the packages in this repository, in English, Chinese and Japanese. Built with [Fumadocs](https://fumadocs.dev) on Next.js as a static export, hosted on Vercel (root directory `website`).

```bash
bun install
bun run dev     # http://localhost:3000/en/docs/
bun run build   # static site in out/
bun run start   # serve out/
```

- Pages: `content/docs/*.mdx` (English), `*.zh.mdx` and `*.ja.mdx`; order in `meta.json`, `meta.zh.json` and `meta.ja.json`. Bold labels must match `Editor/Defaults/*.apl.txt`.
- Addresses without a language, such as `/docs/avatar-pose-library/`, go to the language of the browser. Released `package.json` files link to them, so keep them working.
- `/index.json` is the VPM listing, built from `listing.json` and `../versions.json`. Packaging reads the same metadata. Edit `content/index*.mdx.template` for installation pages. The build expands both repository placeholders before indexing.

## Release notes

The command `tools/release.ps1 Prepare` generates `content/changelog/<package>/<version>.md` with an ISO UTC date in frontmatter and English Markdown. Optional `<version>.<locale>.md` files contain translated bodies only. Keep section headings at level three. Restart dev after editing notes. Build and type checks regenerate the ignored changelog pages. Link to versions with fragments such as `#v2.1.0`.

## Verification

`bun run build` checks the generated site. Use `bun run verify` to recheck an existing export against translations, links, metadata, search, Markdown and VPM history.
