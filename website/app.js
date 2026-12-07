(() => {
  const body = document.getElementById('preview-body');
  const tabs = document.querySelectorAll('.app-tab');

  // Interactive preview state
  const state = {
    tab: 'components',
    reshade: true,
    renodx: false,
    relimiter: true,
    nrMethod: 'GITC Uplift',
    nrInstalled: true,
    neuralSliders: true,
    launchpad: false,
    dlssSr: '310.9.16',
    streamline: '2.14.16.0',
    statusMsg: '',
  };

  function setStatus(msg) {
    state.statusMsg = msg;
    const el = document.getElementById('preview-status');
    if (el) el.textContent = msg;
  }

  function render() {
    if (state.tab === 'components') {
      body.innerHTML = `
        <div class="game-banner">
          <div>
            <h3>Alan Wake 2</h3>
            <div class="chips">
              <span class="chip">Epic</span>
              <span class="chip">Northlight</span>
              <span class="chip">DX12</span>
              <span class="chip">64-bit</span>
              <span class="chip blue">RenoDX HDR</span>
            </div>
          </div>
          <span class="chip green">Detected</span>
        </div>
        <div class="mock-grid">
          <div class="mock-card">
            <div>
              <div class="mock-card-head">
                <span class="mock-card-title">ReShade</span>
                <span class="chip ${state.reshade ? 'green' : ''}">${state.reshade ? '6.8.0' : 'Ready'}</span>
              </div>
              <p class="mock-card-desc">Stable channel · global shaders &amp; add-ons</p>
            </div>
            <button class="mock-btn ${state.reshade ? 'done' : ''}" data-act="toggle-rs">${state.reshade ? 'Installed (click to remove)' : 'Install ReShade'}</button>
          </div>
          <div class="mock-card">
            <div>
              <div class="mock-card-head">
                <span class="mock-card-title">RenoDX HDR</span>
                <span class="chip ${state.renodx ? 'green' : ''}">${state.renodx ? 'Installed' : 'Ready'}</span>
              </div>
              <p class="mock-card-desc">Native HDR mod — auto-installs ReShade if needed</p>
            </div>
            <button class="mock-btn ${state.renodx ? 'done' : ''}" data-act="toggle-rdx">${state.renodx ? 'Installed' : 'Install RenoDX'}</button>
          </div>
          <div class="mock-card">
            <div>
              <div class="mock-card-head">
                <span class="mock-card-title">ReLimiter</span>
                <span class="chip ${state.relimiter ? 'green' : ''}">${state.relimiter ? 'v4.2' : 'Ready'}</span>
              </div>
              <p class="mock-card-desc">VRR-aware frame limiter · DMFG aware</p>
            </div>
            <button class="mock-btn ${state.relimiter ? 'done' : ''}" data-act="toggle-ul">${state.relimiter ? 'Installed' : 'Install ReLimiter'}</button>
          </div>
          <div class="mock-card">
            <div>
              <div class="mock-card-head">
                <span class="mock-card-title">Gyro4All</span>
                <span class="chip">Ready</span>
              </div>
              <p class="mock-card-desc">Controller gyro camera aiming (offline SP)</p>
            </div>
            <button class="mock-btn" data-act="gyro-note">Configure in ⚙</button>
          </div>
        </div>
        <div class="app-status" id="preview-status">${state.statusMsg}</div>
      `;
    } else if (state.tab === 'neural') {
      const methods = ['GITC Uplift', 'ShortFuse DLSS Tool', 'DLSS5 Tool', 'DLSS5 Feeder'];
      body.innerHTML = `
        <div class="mock-grid" style="margin-bottom:12px;">
          ${methods.map(m => `
            <div class="mock-card ${state.nrMethod === m ? 'active' : ''}" style="padding:10px;">
              <div class="mock-card-head">
                <span class="mock-card-title" style="font-size:12.5px;">${m}</span>
                ${state.nrInstalled && state.nrMethod === m ? '<span class="chip green">Installed</span>' : ''}
              </div>
              <button class="mock-btn ${state.nrMethod === m ? 'done' : ''}" data-method="${m}">${state.nrMethod === m ? 'Selected' : 'Select'}</button>
            </div>
          `).join('')}
        </div>
        <div class="mock-row">
          <div>
            <div class="mock-row-title">DLSS 5 Neural Sliders <span class="chip blue" style="margin-left:6px;">0 ms GPU</span></div>
            <div class="mock-row-sub">6 live in-game sliders &amp; quick presets (Lighting, Shadows, Detail, Tone)</div>
          </div>
          <button class="switch" role="switch" aria-checked="${state.neuralSliders}" aria-label="Toggle DLSS 5 Neural Sliders" data-act="toggle-sliders"></button>
        </div>
        <div class="mock-row">
          <div>
            <div class="mock-row-title">iMMERSE Launchpad</div>
            <div class="mock-row-sub">Optical-flow motion vectors for GITC Uplift in non-DLSS games</div>
          </div>
          <button class="switch" role="switch" aria-checked="${state.launchpad}" aria-label="Toggle iMMERSE Launchpad" data-act="toggle-lp"></button>
        </div>
        <div class="app-status" id="preview-status">${state.statusMsg}</div>
      `;
    } else if (state.tab === 'dlss') {
      body.innerHTML = `
        <div class="mock-row">
          <div>
            <div class="mock-row-title">DLSS Super Resolution</div>
            <div class="mock-row-sub">nvngx_dlss.dll · backed up as .original</div>
          </div>
          <span class="chip green">${state.dlssSr}</span>
        </div>
        <div class="mock-row">
          <div>
            <div class="mock-row-title">Streamline Interposer</div>
            <div class="mock-row-sub">sl.interposer.dll · batch-deployable across all games</div>
          </div>
          <span class="chip green">${state.streamline}</span>
        </div>
        <div class="mock-row">
          <div>
            <div class="mock-row-title">NVIDIA Driver Profile</div>
            <div class="mock-row-sub">SR Preset K · RR Preset E · FG Mode: Fixed · Low Latency: Ultra</div>
          </div>
          <span class="chip blue">NVAPI</span>
        </div>
        <div style="margin-top:12px;">
          <button class="mock-btn" data-act="swap-dlss">Simulate Quick Apply (Latest DLSS + Presets)</button>
        </div>
        <div class="app-status" id="preview-status">${state.statusMsg}</div>
      `;
    } else {
      body.innerHTML = `
        <pre class="mock-code"><span class="comment"># Control RHI from terminal or any MCP AI agent</span>
<span class="cmd">&gt; .\RHI.Cli</span> status "Alan Wake 2"
{ "game": "Alan Wake 2", "api": "DirectX12", "installed": ["reshade", "renodx", "relimiter"] }

<span class="cmd">&gt; .\RHI.Cli</span> bulk-install relimiter <span class="flag">--all</span>
{ "changed": 91, "needsConfirmation": 3, "failed": 0 }

<span class="cmd">&gt; .\RHI.Cli</span> dlss batch-deploy <span class="flag">--all --sr latest --streamline latest</span>
{ "updated": 42, "unchanged": 19, "failed": 0 }</pre>
        <div class="app-status" id="preview-status">29 native MCP tools via RHI.Cli.exe mcp --start</div>
      `;
    }

    // Wire interactive preview buttons
    body.querySelectorAll('[data-act]').forEach(el => {
      el.addEventListener('click', () => {
        const act = el.getAttribute('data-act');
        if (act === 'toggle-rs') {
          state.reshade = !state.reshade;
          setStatus(state.reshade ? 'ReShade 6.8.0 installed.' : 'ReShade removed — clicking Install on RenoDX or ReLimiter will reinstall it automatically.');
          render();
        } else if (act === 'toggle-rdx') {
          if (!state.renodx && !state.reshade) {
            state.reshade = true;
            state.renodx = true;
            setStatus('Auto-installed ReShade 6.8.0 first, then installed RenoDX HDR.');
          } else {
            state.renodx = !state.renodx;
            setStatus(state.renodx ? 'RenoDX HDR installed.' : 'RenoDX HDR removed.');
          }
          render();
        } else if (act === 'toggle-ul') {
          if (!state.relimiter && !state.reshade) {
            state.reshade = true;
            state.relimiter = true;
            setStatus('Auto-installed ReShade 6.8.0 first, then installed ReLimiter.');
          } else {
            state.relimiter = !state.relimiter;
            setStatus(state.relimiter ? 'ReLimiter v4.2 installed.' : 'ReLimiter removed.');
          }
          render();
        } else if (act === 'gyro-note') {
          setStatus('Gyro4All installs as winmm.dll, version.dll, or gyro4all.asi in Game Settings ⚙.');
        } else if (act === 'toggle-sliders') {
          state.neuralSliders = !state.neuralSliders;
          setStatus(state.neuralSliders ? 'Deployed renodx-dlss5sliders.addon64.' : 'Removed renodx-dlss5sliders.addon64.');
          render();
        } else if (act === 'toggle-lp') {
          state.launchpad = !state.launchpad;
          setStatus(state.launchpad ? 'Enabled iMMERSE Launchpad above Uplift.fx.' : 'Disabled iMMERSE Launchpad.');
          render();
        } else if (act === 'swap-dlss') {
          state.dlssSr = '310.9.16';
          state.streamline = '2.14.16.0';
          setStatus('Applied latest DLSS 310.9.16, Streamline 2.14.16.0, and NVAPI presets.');
          render();
        }
      });
    });

    body.querySelectorAll('[data-method]').forEach(el => {
      el.addEventListener('click', () => {
        state.nrMethod = el.getAttribute('data-method');
        setStatus(`Selected ${state.nrMethod} — DLSS 5 Neural Sliders works with every 64-bit method.`);
        render();
      });
    });
  }

  tabs.forEach(t => {
    t.addEventListener('click', () => {
      tabs.forEach(x => x.setAttribute('aria-selected', 'false'));
      t.setAttribute('aria-selected', 'true');
      state.tab = t.getAttribute('data-tab');
      state.statusMsg = '';
      render();
    });
  });

  render();

  // Copy buttons for CLI/MCP snippets
  document.querySelectorAll('.copy-btn').forEach(btn => {
    btn.addEventListener('click', async () => {
      const target = document.getElementById(btn.getAttribute('data-copy'));
      if (!target) return;
      try {
        await navigator.clipboard.writeText(target.innerText);
        const orig = btn.textContent;
        btn.textContent = 'Copied!';
        setTimeout(() => { btn.textContent = orig; }, 1500);
      } catch {}
    });
  });

  // Fetch latest release tag from GitHub (non-blocking, graceful fallback)
  fetch('https://api.github.com/repos/RankFTW/RHI/releases/latest', { headers: { Accept: 'application/vnd.github+json' } })
    .then(r => r.ok ? r.json() : null)
    .then(data => {
      if (data && data.tag_name) {
        const badge = document.getElementById('latest-badge');
        if (badge) badge.textContent = `Latest ${data.tag_name} · Free & Open Source · Windows 10 & 11`;
      }
    })
    .catch(() => {});
})();
