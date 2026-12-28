import { createMDX } from 'fumadocs-mdx/next';

const withMDX = createMDX();

/** @type {import('next').NextConfig} */
const config = {
  output: 'export',
  // GitHub Pages serves folders with an index.html
  trailingSlash: true,
  // the repository root has its own lockfile; this site is a project of its own
  turbopack: {
    root: import.meta.dirname,
  },
  reactStrictMode: true,
};

export default withMDX(config);
