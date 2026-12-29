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

  async function syncLatestRelease() {
    try {
      const res = await fetch(RELEASE_API, { headers: { Accept: 'application/vnd.github+json' } });
      if (!res.ok) return;
      const rel = await res.json();
      const tag = rel.tag_name || 'v1.3.0';
      const assets = Array.isArray(rel.assets) ? rel.assets : [];

      const setupAsset = assets.find(a => /setup.*\.exe$/i.test(a.name)) || assets.find(a => /\.exe$/i.test(a.name));
      const zipAsset = assets.find(a => /\.zip$/i.test(a.name));

      const navVer = document.getElementById('nav-version');
      const heroMeta = document.getElementById('hero-meta');
      const changelogVer = document.getElementById('changelog-version');
      const changelogDate = document.getElementById('changelog-date');
      const allLink = document.getElementById('all-releases-link');

      if (navVer) navVer.textContent = tag;
      if (heroMeta) heroMeta.textContent = `${tag} · Windows 10 / 11 (64位) · 免费开源`;
      if (changelogVer) changelogVer.textContent = rel.name || `Zypora ${tag}`;
      if (changelogDate && rel.published_at) {
        changelogDate.textContent = rel.published_at.slice(0, 10);
      }
      if (allLink && rel.html_url) allLink.href = rel.html_url;

      const btnSetup = document.getElementById('btn-setup');
      const btnSetupLabel = document.getElementById('btn-setup-label');
      const btnSetupSub = document.getElementById('btn-setup-sub');
      const btnPortable = document.getElementById('btn-portable');
      const btnPortableSub = document.getElementById('btn-portable-sub');

      if (setupAsset && btnSetup) {
        btnSetup.href = setupAsset.browser_download_url;
        if (btnSetupLabel) btnSetupLabel.textContent = `下载 Windows 安装版 (${tag})`;
        if (btnSetupSub) btnSetupSub.textContent = `${formatSize(setupAsset.size)} · 自动关联 .md · 创建快捷方式`;
      } else if (zipAsset && btnSetup) {
        // 若尚未上传 Setup.exe，主按钮自动回退为 zip，避免 404
        btnSetup.href = zipAsset.browser_download_url;
        if (btnSetupLabel) btnSetupLabel.textContent = `下载 Windows 版 (${tag})`;
        if (btnSetupSub) btnSetupSub.textContent = `${formatSize(zipAsset.size)} · 解压双击即可运行`;
      }

      if (zipAsset && btnPortable) {
        btnPortable.href = zipAsset.browser_download_url;
        if (btnPortableSub) btnPortableSub.textContent = `${formatSize(zipAsset.size)} · 解压即运行 · 无需安装`;
      }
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
