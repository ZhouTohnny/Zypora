(() => {
  const REPO = 'ZhouTohnny/Zypora';
  const RELEASE_API = `https://api.github.com/repos/${REPO}/releases/latest`;
  const UPDATE_JSON = `https://cdn.jsdelivr.net/gh/${REPO}@main/update.json`;

  const THEME_LABELS = { light: '常规 ▾', dark: '夜间 ▾', eye: '护眼 ▾' };
  const THEME_ORDER = ['light', 'dark', 'eye'];

  // 1. 主题切换（同步整页与演示窗口）
  const html = document.documentElement;
  const themeBtns = document.querySelectorAll('[data-theme-target]');
  const demoThemeLabel = document.getElementById('demo-theme-label');

  function applyTheme(theme) {
    const valid = THEME_ORDER.includes(theme) ? theme : 'light';
    html.setAttribute('data-theme', valid);
    themeBtns.forEach(btn => {
      btn.classList.toggle('active', btn.dataset.themeTarget === valid);
    });
    if (demoThemeLabel) demoThemeLabel.textContent = THEME_LABELS[valid];
    try { localStorage.setItem('zypora-web-theme', valid); } catch {}
  }

  themeBtns.forEach(btn => {
    btn.addEventListener('click', () => applyTheme(btn.dataset.themeTarget));
  });

  const demoThemeCycle = document.getElementById('demo-theme-cycle');
  if (demoThemeCycle) {
    demoThemeCycle.addEventListener('click', () => {
      const cur = html.getAttribute('data-theme') || 'light';
      const next = THEME_ORDER[(THEME_ORDER.indexOf(cur) + 1) % THEME_ORDER.length];
      applyTheme(next);
    });
  }

  let savedTheme = null;
  try { savedTheme = localStorage.getItem('zypora-web-theme'); } catch {}
  if (savedTheme) {
    applyTheme(savedTheme);
  } else if (window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches) {
    applyTheme('dark');
  }

  // 2. 交互式演示窗口：预览 / 原生 / 阅读 切换
  const demoWindow = document.getElementById('demo-window');
  const demoPreview = document.getElementById('demo-preview');
  const demoRaw = document.getElementById('demo-raw');
  const segBtns = document.querySelectorAll('[data-demo-mode]');
  const exitReadBtn = document.getElementById('demo-exit-read');

  function setDemoMode(mode) {
    if (!demoWindow) return;
    demoWindow.setAttribute('data-mode', mode);
    segBtns.forEach(b => {
      const active = b.dataset.demoMode === mode;
      b.classList.toggle('active', active);
      b.setAttribute('aria-selected', String(active));
    });
    if (demoPreview && demoRaw) {
      const isRaw = mode === 'raw';
      demoPreview.hidden = isRaw;
      demoRaw.hidden = !isRaw;
    }
  }

  segBtns.forEach(b => b.addEventListener('click', () => setDemoMode(b.dataset.demoMode)));
  if (exitReadBtn) exitReadBtn.addEventListener('click', () => setDemoMode('preview'));

  // 演示窗口里的任务复选框可交互勾选
  document.querySelectorAll('.task-item input[type="checkbox"]').forEach(cb => {
    cb.addEventListener('change', () => {
      cb.closest('.task-item')?.classList.toggle('checked', cb.checked);
    });
  });

  // 3. 自动同步 GitHub 最新 Release 下载链接与版本信息
  function formatSize(bytes) {
    if (!bytes || bytes <= 0) return '';
    return (bytes / (1024 * 1024)).toFixed(1) + ' MB';
  }

  async function applyReleaseData({ tag, name, publishedAt, htmlUrl, setup, zip, sha256 }) {
    const navVer = document.getElementById('nav-version');
    const heroMeta = document.getElementById('hero-meta');
    const changelogVer = document.getElementById('changelog-version');
    const changelogDate = document.getElementById('changelog-date');
    const allLink = document.getElementById('all-releases-link');

    if (navVer) navVer.textContent = tag;
    if (heroMeta) heroMeta.textContent = `${tag} · Windows 10 / 11 (64位) · 免费开源`;
    if (changelogVer) changelogVer.textContent = name || `Zypora ${tag}`;
    if (changelogDate && publishedAt) {
      changelogDate.textContent = publishedAt.slice(0, 10);
    }
    if (allLink && htmlUrl) allLink.href = htmlUrl;

    const btnSetup = document.getElementById('btn-setup');
    const btnSetupLabel = document.getElementById('btn-setup-label');
    const btnSetupSub = document.getElementById('btn-setup-sub');
    const btnPortable = document.getElementById('btn-portable');
    const btnPortableSub = document.getElementById('btn-portable-sub');

    if (setup && btnSetup) {
      btnSetup.href = setup.url;
      if (btnSetupLabel) btnSetupLabel.textContent = `下载 Windows 安装版 (${tag})`;
      if (btnSetupSub) btnSetupSub.textContent = `${formatSize(setup.size)} · 自动关联 .md · 创建快捷方式`;
    } else if (zip && btnSetup) {
      btnSetup.href = zip.url;
      if (btnSetupLabel) btnSetupLabel.textContent = `下载 Windows 版 (${tag})`;
      if (btnSetupSub) btnSetupSub.textContent = `${formatSize(zip.size)} · 解压双击即可运行`;
    }

    if (zip && btnPortable) {
      btnPortable.href = zip.url;
      if (btnPortableSub) btnPortableSub.textContent = `${formatSize(zip.size)} · 解压即运行 · 无需安装`;
    }

    if (sha256) {
      const shaRow = document.getElementById('sha-row');
      const shaVal = document.getElementById('sha-value');
      if (shaVal) shaVal.textContent = sha256;
      if (shaRow) shaRow.hidden = false;
    }
  }

  async function syncLatestRelease() {
    // 优先走同域 Cloudflare Pages Function 代理（国内免代理直连 + 高速下载中转）
    try {
      const proxyRes = await fetch('/api/latest');
      if (proxyRes.ok) {
        const ct = proxyRes.headers.get('content-type') || '';
        if (ct.includes('application/json')) {
          const data = await proxyRes.json();
          if (data && data.tag) {
            applyReleaseData(data);
            return;
          }
        }
      }
    } catch {}

    // 回退到 GitHub Releases API（GitHub Pages 静态托管或本地预览时使用）
    try {
      const res = await fetch(RELEASE_API, { headers: { Accept: 'application/vnd.github+json' } });
      if (!res.ok) return;
      const rel = await res.json();
      const assets = Array.isArray(rel.assets) ? rel.assets : [];
      const setupAsset = assets.find(a => /setup.*\.exe$/i.test(a.name)) || assets.find(a => /\.exe$/i.test(a.name));
      const zipAsset = assets.find(a => /\.zip$/i.test(a.name));

      applyReleaseData({
        tag: rel.tag_name || 'v1.3.0',
        name: rel.name || `Zypora ${rel.tag_name || 'v1.3.0'}`,
        publishedAt: rel.published_at || '',
        htmlUrl: rel.html_url || '',
        setup: setupAsset ? { name: setupAsset.name, size: setupAsset.size, url: setupAsset.browser_download_url } : null,
        zip: zipAsset ? { name: zipAsset.name, size: zipAsset.size, url: zipAsset.browser_download_url } : null,
        sha256: '',
      });
    } catch {
      // 离线或受限时保持默认静态链接
    }
  }

  async function syncUpdateJson() {
    try {
      const res = await fetch(UPDATE_JSON);
      if (!res.ok) return;
      const data = await res.json();
      if (data.sha256) {
        const shaRow = document.getElementById('sha-row');
        const shaVal = document.getElementById('sha-value');
        if (shaVal) shaVal.textContent = data.sha256;
        if (shaRow) shaRow.hidden = false;
      }
    } catch {}
  }

  const copyBtn = document.getElementById('copy-sha');
  if (copyBtn) {
    copyBtn.addEventListener('click', async () => {
      const text = document.getElementById('sha-value')?.textContent || '';
      if (!text) return;
      try {
        await navigator.clipboard.writeText(text);
        copyBtn.textContent = '已复制';
        setTimeout(() => { copyBtn.textContent = '复制'; }, 1800);
      } catch {}
    });
  }

  syncLatestRelease();
  syncUpdateJson();
})();
