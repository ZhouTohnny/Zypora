const REPO = 'ZhouTohnny/Zypora';
const RELEASE_API = `https://api.github.com/repos/${REPO}/releases/latest`;
const UPDATE_JSON = `https://raw.githubusercontent.com/${REPO}/main/update.json`;

export async function onRequestGet() {
  try {
    const [relRes, updRes] = await Promise.all([
      fetch(RELEASE_API, {
        headers: {
          'User-Agent': 'Zypora-Pages-Proxy',
          'Accept': 'application/vnd.github+json',
        },
        cf: { cacheTtl: 300, cacheEverything: true },
      }),
      fetch(UPDATE_JSON, {
        headers: { 'User-Agent': 'Zypora-Pages-Proxy' },
        cf: { cacheTtl: 300, cacheEverything: true },
      }).catch(() => null),
    ]);

    if (!relRes.ok) {
      return new Response(JSON.stringify({ error: 'upstream_failed', status: relRes.status }), {
        status: 502,
        headers: { 'Content-Type': 'application/json; charset=utf-8' },
      });
    }

    const rel = await relRes.json();
    const assets = Array.isArray(rel.assets) ? rel.assets : [];
    const setupAsset = assets.find(a => /setup.*\.exe$/i.test(a.name)) || assets.find(a => /\.exe$/i.test(a.name));
    const zipAsset = assets.find(a => /\.zip$/i.test(a.name));

    let sha256 = '';
    if (updRes && updRes.ok) {
      try {
        const upd = await updRes.json();
        sha256 = upd.sha256 || '';
      } catch {}
    }

    const payload = {
      tag: rel.tag_name || 'v1.3.0',
      name: rel.name || `Zypora ${rel.tag_name || 'v1.3.0'}`,
      publishedAt: rel.published_at || '',
      htmlUrl: rel.html_url || `https://github.com/${REPO}/releases/latest`,
      sha256,
      setup: setupAsset
        ? { name: setupAsset.name, size: setupAsset.size, url: '/download/setup' }
        : null,
      zip: zipAsset
        ? { name: zipAsset.name, size: zipAsset.size, url: '/download/zip' }
        : null,
    };

    return new Response(JSON.stringify(payload), {
      headers: {
        'Content-Type': 'application/json; charset=utf-8',
        'Cache-Control': 'public, max-age=300',
      },
    });
  } catch (err) {
    return new Response(JSON.stringify({ error: String(err) }), {
      status: 500,
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
    });
  }
}
