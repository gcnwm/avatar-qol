import Link from 'next/link';

// No landing page of its own: the introduction is the start of the docs.
export default async function HomePage({ params }: PageProps<'/[lang]'>) {
  const { lang } = await params;
  const href = `/${lang}/docs`;

  return (
    <>
      <meta httpEquiv="refresh" content={`0; url=${href}`} />
      <Link href={href} className="m-auto underline">
        {{ zh: '前往文档', ja: 'ドキュメントへ' }[lang] ?? 'Go to the docs'}
      </Link>
    </>
  );
}
