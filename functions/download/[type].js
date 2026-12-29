const REPO = 'ZhouTohnny/Zypora';
const RELEASE_API = `https://api.github.com/repos/${REPO}/releases/latest`;

export async function onRequestGet(context) {
  const type = (context.params.type || '').toLowerCase();
  if (type !== 'setup' && type !== 'zip') {
    return new Response('Not Found', { status: 404 });
  }

  try {
    const relRes = await fetch(RELEASE_API, {
      headers: {
        'User-Agent': 'Zypora-Pages-Proxy',
        'Accept': 'application/vnd.github+json',
      },
      cf: { cacheTtl: 300, cacheEverything: true },
    });

    if (!relRes.ok) {
      return new Response('Failed to fetch latest release info', { status: 502 });
    }

    const rel = await relRes.json();
    const assets = Array.isArray(rel.assets) ? rel.assets : [];

    const asset = type === 'setup'
      ? (assets.find(a => /setup.*\.exe$/i.test(a.name)) || assets.find(a => /\.exe$/i.test(a.name)))
      : assets.find(a => /\.zip$/i.test(a.name));

    if (!asset || !asset.browser_download_url) {
      return new Response('Release asset not found', { status: 404 });
    }

    // 由 Cloudflare 边缘节点代拉 GitHub Release 文件并流式转发给用户，国内免代理直连下载
    const fileRes = await fetch(asset.browser_download_url, {
      headers: { 'User-Agent': 'Zypora-Pages-Proxy' },
      redirect: 'follow',
    });

    if (!fileRes.ok || !fileRes.body) {
      return new Response('Failed to download asset from upstream', { status: 502 });
    }

    const headers = new Headers();
    headers.set('Content-Type', 'application/octet-stream');
    headers.set('Content-Disposition', `attachment; filename="${asset.name}"`);
    headers.set('Cache-Control', 'public, max-age=600');
    const contentLength = fileRes.headers.get('Content-Length') || (asset.size ? String(asset.size) : '');
    if (contentLength) headers.set('Content-Length', contentLength);

    return new Response(fileRes.body, {
      status: 200,
      headers,
    });
  } catch (err) {
    return new Response('Download proxy error: ' + String(err), { status: 500 });
  }
}
