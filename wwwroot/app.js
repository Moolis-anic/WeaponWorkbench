(function () {
  'use strict';

  const $ = (id) => document.getElementById(id);
  const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const clone = (o) => JSON.parse(JSON.stringify(o));
  const num = (v, d = 1) => (v == null || Number.isNaN(Number(v)) ? '—' : Number(v).toFixed(d));
  const signed = (v, d = 1) => (v > 0 ? '+' : '') + Number(v).toFixed(d);

  const icon = (name) => `<svg class="ic" aria-hidden="true"><use href="#i-${name}"></use></svg>`;

  const CLASS_ICON = {
    assaultRifle: 'rifle', assaultCarbine: 'carbine', smg: 'smg', pistol: 'pistol', shotgun: 'shotgun',
    sniperRifle: 'sniper', marksmanRifle: 'dmr', machinegun: 'lmg', grenadeLauncher: 'launcher', specialWeapon: 'special'
  };

  const SLOT_LABELS = {
    mod_pistol_grip: '手枪握把', mod_pistolgrip: '手枪握把', mod_magazine: '弹匣', mod_reciever: '机匣', mod_receiver: '机匣',
    mod_stock: '枪托', mod_charge: '拉机柄', mod_barrel: '枪管', mod_muzzle: '枪口', mod_handguard: '护木',
    mod_gas_block: '导气箍', mod_scope: '瞄具', mod_sight_rear: '后准星', mod_sight_front: '前准星', mod_foregrip: '前握把',
    mod_mount: '导轨', mod_bipod: '两脚架', mod_flashlight: '照明设备', mod_ubgl: '下挂榴弹', mod_silencer: '消音器',
    mod_pistol_slide: '套筒', mod_trigger: '扳机', mod_hammer: '击锤', mod_catch: '卡榫', mod_equipment: '设备'
  };

  const OPTIONAL_FIELDS = [
    ['magazine', 'optMagazine'], ['optic', 'optOptic'], ['tactical', 'optTactical'],
    ['foregrip', 'optForegrip'], ['bipod', 'optBipod']
  ];

  const S = {
    boot: null,
    profileId: '',
    weapons: [],
    presets: [],
    builds: [],
    buildSearch: '',
    activePresetId: null,
    classFilter: 'all',
    search: '',
    sort: 'recommend',
    selectedTpl: null,
    detail: null,
    tree: null,
    options: defaultOptions(),
    evaluation: null,
    proposals: [],
    selectedProposal: -1,
    editingId: null,
    loadedReadOnly: false,
    name: '',
    nameTouched: false,
    picker: null,
    applyProfRecoil: false,
    skills: null,
    activeTab: 'plans',
    busy: false,
    evalSeq: 0,
    weightTimer: null,
    gunsmithTasks: [],
    gunsmithSearch: '',
    gunsmithTask: null,
    gunsmithCustom: null,
    gunsmithCheck: null,
    gunsmithSolution: null,
    gunsmithBusy: false,
    gunsmithSeq: 0,
    customReqItems: [],
    cgSearch: ''
  };

  function defaultOptions() {
    return { suppressor: false, maxWeight: null, magazine: false, optic: false, tactical: false, foregrip: false, bipod: false };
  }

  function defaultOptionsFor(detail) {
    const o = defaultOptions();
    if (detail && detail.forcedSilencer) o.suppressor = true;
    else if (detail && (detail.unsolvable || detail.silencerAvailable === false)) o.suppressor = false;
    return o;
  }

  async function api(path, opts) {
    const o = Object.assign({ headers: {} }, opts || {});
    o.headers = Object.assign({ 'Accept': 'application/json' }, o.headers || {});
    if (o.body && !o.headers['Content-Type']) o.headers['Content-Type'] = 'application/json';
    if (o.method && o.method !== 'GET') o.headers['X-Workbench-Request'] = '1';
    const res = await fetch('/weapon-workbench/api' + path, o);
    let data = null;
    const text = await res.text();
    try { data = text ? JSON.parse(text) : null; } catch { data = { error: text }; }
    if (!res.ok) throw new Error((data && data.error) || ('请求失败 HTTP ' + res.status));
    return data;
  }

  function toast(msg, bad) {
    const el = $('toast');
    el.textContent = msg;
    el.className = 'toast' + (bad ? ' bad' : '');
    clearTimeout(toast._t);
    toast._t = setTimeout(() => el.classList.add('hidden'), bad ? 5200 : 3200);
  }

  function setServerState(ok, text) {
    const el = $('serverState');
    el.textContent = text || (ok ? '已连接' : '未连接');
    el.className = 'state-pill ' + (ok ? 'ok' : 'bad');
  }

  function classIcon(classKey) {
    return CLASS_ICON[classKey] || 'rifle';
  }

  function slotLabel(name) {
    if (SLOT_LABELS[name]) return SLOT_LABELS[name];
    if (name && name.indexOf('mod_tactical') === 0) return '战术设备';
    if (name && name.indexOf('mod_muzzle') === 0) return '枪口';
    if (name && name.indexOf('mod_scope') === 0) return '瞄具';
    if (name && name.indexOf('mod_mount') === 0) return '导轨';
    return String(name || '').replace(/^mod_/, '');
  }

  function slotIcon(name) {
    if (!name) return 'slot-other';
    if (name.indexOf('mod_barrel') === 0) return 'slot-barrel';
    if (name.indexOf('mod_muzzle') === 0 || name.indexOf('mod_silencer') === 0) return 'slot-muzzle';
    if (name.indexOf('mod_magazine') === 0) return 'slot-mag';
    if (name.indexOf('mod_scope') === 0) return 'slot-optic';
    if (name.indexOf('mod_pistol_grip') === 0 || name.indexOf('mod_pistolgrip') === 0) return 'slot-grip';
    if (name.indexOf('mod_stock') === 0) return 'slot-stock';
    if (name.indexOf('mod_handguard') === 0) return 'slot-handguard';
    if (name.indexOf('mod_tactical') === 0 || name.indexOf('mod_flashlight') === 0) return 'slot-tactical';
    if (name.indexOf('mod_foregrip') === 0) return 'slot-foregrip';
    if (name.indexOf('mod_bipod') === 0) return 'slot-bipod';
    if (name.indexOf('mod_mount') === 0) return 'slot-mount';
    if (name.indexOf('mod_reciever') === 0 || name.indexOf('mod_receiver') === 0 || name.indexOf('mod_pistol_slide') === 0) return 'slot-receiver';
    if (name.indexOf('mod_gas_block') === 0) return 'slot-gas';
    if (name.indexOf('mod_charge') === 0) return 'slot-charge';
    if (name.indexOf('mod_sight') === 0) return 'slot-sight';
    return 'slot-other';
  }

  function slotKind(name) {
    if (!name) return 'none';
    if (name.indexOf('mod_magazine') === 0) return 'magazine';
    if (name.indexOf('mod_scope') === 0 || name.indexOf('mod_mount') === 0) return 'optic';
    if (name.indexOf('mod_tactical') === 0 || name.indexOf('mod_flashlight') === 0) return 'tactical';
    if (name.indexOf('mod_foregrip') === 0) return 'foregrip';
    if (name.indexOf('mod_bipod') === 0) return 'bipod';
    return 'none';
  }

  function itemOf(tpl) {
    return (S.detail && S.detail.itemMap && S.detail.itemMap[tpl]) || null;
  }

  function treeHasSilencer(tree) {
    if (!tree) return false;
    const it = itemOf(tree.tpl);
    if (it && it.silencer) return true;
    return Object.values(tree.mods || {}).some(treeHasSilencer);
  }

  function optionsFromTree(tree) {
    const opts = defaultOptions();
    opts.suppressor = treeHasSilencer(tree);
    const walk = (node) => {
      if (!node) return;
      for (const [slot, child] of Object.entries(node.mods || {})) {
        const k = slotKind(slot);
        if (k !== 'none') opts[k] = true;
        walk(child);
      }
    };
    walk(tree);
    return opts;
  }

  function setAt(tree, path, slotName, child) {
    const next = clone(tree);
    let node = next;
    for (const step of path) {
      if (!node.mods || !node.mods[step]) return next;
      node = node.mods[step];
    }
    if (!node.mods) node.mods = {};
    if (child) node.mods[slotName] = child; else delete node.mods[slotName];
    return next;
  }

  function statChips(item, compact) {
    if (!item) return '';
    const parts = [];
    if (Math.abs(item.ergo || 0) > 0.001) parts.push(`<span class="slot-stat ${item.ergo > 0 ? 'pos' : 'neg'}">人机 ${signed(item.ergo, 1)}</span>`);
    if (Math.abs(item.recoil || 0) > 0.001) parts.push(`<span class="slot-stat ${item.recoil < 0 ? 'pos' : 'neg'}">后坐 ${signed(item.recoil, 1)}%</span>`);
    if (Math.abs(item.accuracy || 0) > 0.001) parts.push(`<span class="slot-stat ${item.accuracy > 0 ? 'pos' : 'neg'}">精度 ${signed(item.accuracy, 1)}%</span>`);
    if (Math.abs(item.coi || 0) > 0.001) parts.push(`<span class="slot-stat">COI ${num(item.coi, 3)}</span>`);
    if (Math.abs(item.velocity || 0) > 0.001) parts.push(`<span class="slot-stat ${item.velocity > 0 ? 'pos' : 'neg'}">初速 ${signed(item.velocity, 1)}%</span>`);
    if (Math.abs(item.loudness || 0) > 0.001) parts.push(`<span class="slot-stat ${item.loudness < 0 ? 'pos' : 'neg'}">开火声音 ${signed(item.loudness, 0)}</span>`);
    if (!compact && Math.abs(item.weight || 0) > 0.001) parts.push(`<span class="slot-stat">${num(item.weight, 3)}kg</span>`);
    if (item.silencer) parts.push('<span class="slot-stat sil">消音</span>');
    return parts.join('');
  }

  // ---------- boot / profiles ----------
  async function init() {
    bindEvents();
    try {
      const boot = await api('/bootstrap');
      S.boot = boot;
      setServerState(true, '已连接 · ' + boot.version);
      const saved = localStorage.getItem('ww.profile') || '';
      const profiles = boot.profiles || [];
      if (!profiles.length) {
        setServerState(false, '没有可用存档');
        $('weaponList').innerHTML = '<div class="side-empty">未找到允许访问的存档，请检查服务器日志或 config.json。</div>';
        return;
      }
      S.profileId = profiles.some((p) => p.id === saved) ? saved : profiles[0].id;
      renderProfiles();
      await loadBuilds();
      await loadWeapons();
      await loadGunsmithTasks();
    } catch (e) {
      setServerState(false, '连接失败');
      $('weaponList').innerHTML = '<div class="side-empty">' + esc(e.message) + '</div>';
      $('weaponCount').textContent = '错误';
    }
  }

  function renderProfiles() {
    const sel = $('profileSelect');
    const profiles = (S.boot && S.boot.profiles) || [];
    sel.innerHTML = profiles.map((p) => {
      const label = (p.nickname || p.username || p.id) + ' · ' + p.buildCount + ' 预设' + (p.inRaid ? ' · 战局中' : '');
      return `<option value="${esc(p.id)}" ${p.id === S.profileId ? 'selected' : ''}>${esc(label)}</option>`;
    }).join('');
  }

  async function onProfileChange() {
    S.profileId = $('profileSelect').value;
    localStorage.setItem('ww.profile', S.profileId);
    S.editingId = null;
    S.activePresetId = null;
    S.loadedReadOnly = false;
    S.buildSearch = '';
    if ($('buildSearch')) $('buildSearch').value = '';
    await loadBuilds();
    await loadWeapons();
    if (S.selectedTpl) {
      const detail = await api('/weapon/' + encodeURIComponent(S.selectedTpl) + '?profileId=' + encodeURIComponent(S.profileId));
      detail.itemMap = {};
      for (const it of (detail.items || [])) detail.itemMap[it.tpl] = it;
      S.detail = detail;
      renderWeaponView();
      await evaluateNow();
    }
    toast('已切换存档');
  }

  async function loadWeapons() {
    const q = S.profileId ? ('?profileId=' + encodeURIComponent(S.profileId)) : '';
    const data = await api('/weapons' + q);
    S.weapons = data.weapons || [];
    S.presets = data.presets || [];
    renderChips();
    renderWeaponList();
  }

  function renderChips() {
    const classes = ((S.boot && S.boot.classes) || []).filter((c) => c.auto);
    const seen = new Set();
    const chips = ['<button class="chip ' + (S.classFilter === 'all' ? 'active' : '') + '" data-class="all">全部</button>'];
    for (const c of classes) {
      if (seen.has(c.key)) continue;
      seen.add(c.key);
      chips.push(`<button class="chip ${S.classFilter === c.key ? 'active' : ''}" data-class="${esc(c.key)}">${esc(c.label)}</button>`);
    }
    $('classChips').innerHTML = chips.join('');
  }

  function weaponVisible(w) {
    if (S.classFilter !== 'all' && w.classKey !== S.classFilter) return false;
    if (S.search) {
      const hay = (w.name + ' ' + (w.shortName || '') + ' ' + (w.weaponName || '') + ' ' + w.classLabel + ' ' + w.caliber + ' ' + (w.tpl || w.weaponTpl || '')).toLowerCase();
      if (!hay.includes(S.search.toLowerCase())) return false;
    }
    return true;
  }

  function sortedWeapons(list) {
    const arr = list.slice();
    if (S.sort === 'recommend') {
      arr.sort((a, b) => {
        const ra = a.recommendScore == null ? -1 : a.recommendScore;
        const rb = b.recommendScore == null ? -1 : b.recommendScore;
        return rb - ra || String(a.name).localeCompare(String(b.name), 'zh-CN');
      });
    } else {
      arr.sort((a, b) => String(a.name).localeCompare(String(b.name), 'zh-CN'));
    }
    return arr;
  }

  function presetCard(p) {
    const st = p.stats || {};
    return `
      <button class="weapon-card is-preset ${p.id === S.activePresetId ? 'active' : ''}" data-preset-id="${esc(p.id)}" data-tpl="${esc(p.weaponTpl)}">
        <span class="row1">
          <span class="w-ic">${icon('user')}</span>
          <strong>${esc(p.name)}</strong>
          ${p.recommendRank ? `<span class="rank">#${p.recommendRank}</span>` : ''}
        </span>
        <span class="row2">
          <span class="tag preset-tag">我的预设</span>
          <span class="tag">${esc(p.weaponName)}</span>
          <span class="tag">${esc(p.classLabel)}</span>
          <span class="tag">人机 ${num(st.ergo, 1)}</span>
          <span class="tag">后坐 ${num(st.vertical, 0)}/${num(st.horizontal, 0)}</span>
          ${p.recommendScore != null ? `<span class="tag score">推荐 ${num(p.recommendScore, 0)}</span>` : ''}
        </span>
      </button>`;
  }

  function renderWeaponList() {
    const all = S.weapons.concat(S.presets || []);
    const list = sortedWeapons(all.filter(weaponVisible));
    $('weaponCount').textContent = list.length + ' / ' + all.length;
    if (!list.length) { $('weaponList').innerHTML = '<div class="side-empty">没有匹配的武器或预设。</div>'; return; }
    $('weaponList').innerHTML = list.map((w) => {
      if (w.kind === 'preset') return presetCard(w);
      const st = w.stats || {};
      return `
      <button class="weapon-card ${w.tpl === S.selectedTpl && !S.activePresetId ? 'active' : ''}" data-tpl="${esc(w.tpl)}">
        <span class="row1">
          <span class="w-ic">${icon(classIcon(w.classKey))}</span>
          <strong>${esc(w.name)}</strong>
          ${w.recommendRank ? `<span class="rank">#${w.recommendRank}</span>` : ''}
        </span>
        <span class="row2">
          <span class="tag">${esc(w.classLabel)}</span>
          <span class="tag">${esc(w.caliber || '—')}</span>
          ${w.rpmApplies ? `<span class="tag rpm">${num(w.rpm, 0)} RPM</span>` : ''}
          <span class="tag vel">${icon('velocity')}${num(st.velocity, 0)} m/s</span>
          ${w.recommendScore != null ? `<span class="tag score">推荐 ${num(w.recommendScore, 0)}</span>` : ''}
        </span>
      </button>`;
    }).join('');
  }

  // ---------- weapon detail ----------
  async function openWeapon(tpl) {
    if (S.busy) return;
    try {
      S.busy = true;
      const q = S.profileId ? ('?profileId=' + encodeURIComponent(S.profileId)) : '';
      const detail = await api('/weapon/' + encodeURIComponent(tpl) + q);
      detail.itemMap = {};
      for (const it of (detail.items || [])) detail.itemMap[it.tpl] = it;
      S.selectedTpl = tpl;
      S.detail = detail;
      if (S.gunsmithTask && S.gunsmithTask.weaponTpl !== tpl) { S.gunsmithTask = null; S.gunsmithSolution = null; S.gunsmithCheck = null; }
      if (S.gunsmithCustom && S.gunsmithCustom.weaponTpl !== tpl) { S.gunsmithCustom = null; S.gunsmithSolution = null; S.gunsmithCheck = null; }
      S.tree = clone(detail.baseline);
      S.options = defaultOptionsFor(detail);
      S.evaluation = null;
      S.proposals = [];
      S.selectedProposal = -1;
      S.editingId = null;
      S.activePresetId = null;
      S.loadedReadOnly = false;
      S.name = '';
      S.nameTouched = false;
      S.picker = null;
      S.applyProfRecoil = false;
      S.skills = detail.skills || null;
      renderWeaponList();
      renderWeaponView();
      syncOptionControls();
      renderSlotTree();
      renderProposals();
      renderSaveBox();
      renderPicker();
      renderGunsmithBox();
      switchTab('plans');
      await evaluateNow();
    } catch (e) {
      toast(e.message, true);
    } finally {
      S.busy = false;
    }
  }

  function renderWeaponView() {
    if (!S.detail) return;
    $('emptyState').classList.add('hidden');
    $('weaponView').classList.remove('hidden');
    const w = S.detail.weapon;
    const p = S.detail.policy;
    const base = S.detail.baselineStats || {};
    $('weaponClass').textContent = p.label + ' / ' + w.classKey;
    $('weaponName').textContent = w.name;
    const moaTag = (base.moaValid !== false && Number(base.moa) >= 0.38) ? num(base.moa, 2) : '—';
    $('weaponMeta').innerHTML = `
      <span class="tag">${icon('caliber')}${esc(w.caliber || '—')}</span>
      ${w.rpmApplies ? `<span class="tag rpm">${icon('rpm')}${num(w.rpm, 0)} RPM</span>` : `<span class="tag muted">${icon('rpm')}${num(w.rpm, 0)} RPM · 不计入推荐</span>`}
      <span class="tag vel">${icon('velocity')}${num(base.velocity, 0)} m/s</span>
      <span class="tag">${icon('moa')}MOA ${moaTag}</span>
      <span class="tag">${icon('weight')}${num(base.weight, 3)} kg</span>
      <span class="tag muted">推荐参考：${esc(p.recommendNote || '—')}</span>`;
    const canAuto = !!p.autoGenerate && !(S.detail && S.detail.unsolvable);
    $('generateBtn').disabled = !canAuto;
    $('generateBtn').title = (S.detail && S.detail.unsolvable) ? '该武器结构无解：存在无法填满的必需槽位' : (canAuto ? '' : '该类别不支持自动生成，仅可手动编辑');
  }

  function optionalAvailability() {
    const avail = { magazine: false, optic: false, tactical: false, foregrip: false, bipod: false };
    const items = (S.detail && S.detail.itemMap) || {};
    for (const it of Object.values(items)) {
      for (const slot of (it.slots || [])) {
        if (slot.required) continue;
        const k = slotKind(slot.name);
        if (k !== 'none' && (slot.allowed || []).some((t) => !!items[t])) avail[k] = true;
      }
    }
    return avail;
  }

  function syncOptionControls() {
    const d = S.detail || {};
    const forced = !!d.forcedSilencer;
    const unsolvable = !!d.unsolvable;
    const silAvail = d.silencerAvailable !== false;
    const sup = $('optSuppressor');
    if (forced) S.options.suppressor = true;
    else if (unsolvable || !silAvail) S.options.suppressor = false;
    sup.checked = forced ? true : !!S.options.suppressor;
    sup.disabled = forced || unsolvable || !silAvail;
    const supCard = sup.closest('.toggle-card');
    const supTip = forced ? '该武器必需消音枪口，不可关闭'
      : (unsolvable ? '该武器结构无解，无法生成方案'
      : (!silAvail ? '该武器没有兼容消音器'
      : '开启后必须安装；关闭时不要求，仍可能按属性自动选择'));
    if (supCard) supCard.title = supTip;
    const supHint = $('optSuppressorHint');
    if (supHint) supHint.textContent = supTip;
    const avail = optionalAvailability();
    for (const [key, id] of OPTIONAL_FIELDS) {
      const input = $(id);
      const ok = !!avail[key];
      input.disabled = !ok;
      input.checked = ok && !!S.options[key];
      if (!ok) S.options[key] = false;
      const card = input.closest('.toggle-card');
      if (card) { card.title = ok ? '' : '该武器没有可用槽位或兼容配件'; card.style.opacity = ok ? '' : '0.45'; }
    }
    $('maxWeight').value = S.options.maxWeight == null ? '' : S.options.maxWeight;
  }

  function readOptionControls(resetProposals) {
    const d = S.detail || {};
    if (d.forcedSilencer) S.options.suppressor = true;
    else if (d.unsolvable || d.silencerAvailable === false) S.options.suppressor = false;
    else S.options.suppressor = $('optSuppressor').checked;
    for (const [key, id] of OPTIONAL_FIELDS) S.options[key] = $(id).checked;
    const raw = $('maxWeight').value.trim();
    const v = raw === '' ? null : Number(raw);
    S.options.maxWeight = v != null && Number.isFinite(v) && v > 0 ? v : null;
    if (resetProposals) {
      S.proposals = [];
      S.selectedProposal = -1;
      renderProposals();
    }
    evaluateNow();
  }

  function statCard(ic, label, value, unit, baseline, better, digits, opts) {
    let delta = '裸枪基准', cls = '';
    let display = num(value, digits);
    if (opts && opts.currentValid === false) {
      display = '—';
      delta = opts.invalidText || '无有效读数';
    } else if (opts && opts.baselineValid === false) {
      delta = opts.invalidBaseText || '基准无效';
    } else if (baseline != null && value != null) {
      const d = value - baseline;
      if (Math.abs(d) > Math.pow(10, -digits) / 2) {
        const good = better === 'high' ? d > 0 : d < 0;
        cls = good ? 'good' : 'bad';
        delta = signed(d, digits) + (unit === 'kg' ? ' kg' : (unit === 'm/s' ? ' m/s' : ''));
      }
    }
    return `<div class="stat-card">
      <div class="lab">${icon(ic)}<span>${esc(label)}</span></div>
      <div class="val">${display}<span class="unit">${esc(unit)}</span></div>
      <div class="delta ${cls}">${esc(delta)}</div>
    </div>`;
  }

  function renderStats() {
    if (!S.detail) return;
    const base = S.detail.baselineStats || {};
    const s = (S.evaluation && S.evaluation.stats) || base;
    $('statsGrid').innerHTML =
      statCard('ergo', '人机工效', s.ergo, '', base.ergo, 'high', 2) +
      statCard('recoil', '垂直后坐力', s.vertical, '', base.vertical, 'low', 0) +
      statCard('recoil', '水平后坐力', s.horizontal, '', base.horizontal, 'low', 0) +
      statCard('moa', '精准度 MOA', s.moa, '', base.moa, 'low', 2, {
        currentValid: s.moaValid !== false,
        baselineValid: base.moaValid !== false && Number(base.moa) >= 0.38,
        invalidText: '无有效枪管',
        invalidBaseText: '基准无效'
      }) +
      statCard('weight', '重量', s.weight, 'kg', base.weight, 'low', 3) +
      statCard('velocity', '膛口初速', s.velocity, 'm/s', base.velocity, 'high', 0) +
      statCard('loudness', '开火声音', s.loudness == null ? 0 : s.loudness, '', base.loudness == null ? 0 : base.loudness, 'low', 0);
    renderSkillPanel();
  }

  const WEAPON_SKILL_LABEL = {
    Pistol: '手枪', Revolver: '左轮手枪', SMG: '冲锋枪', Assault: '突击步枪', Shotgun: '霰弹枪',
    Sniper: '栓动步枪', DMR: '精确射手步枪', LMG: '轻机枪', Launcher: '榴弹发射器', Melee: '近战'
  };

  function renderSkillPanel() {
    const el = $('skillPanel');
    if (!el) return;
    const st = (S.evaluation && S.evaluation.stats) || (S.detail && S.detail.baselineStats) || null;
    const sk = (S.evaluation && S.evaluation.skills) || S.skills || null;
    if (!st || !sk) { el.innerHTML = ''; return; }
    const rows = [];
    const profText = sk.profKey
      ? `${esc(sk.profLabel)}熟练度 Lv.${sk.profLevel} · 人机 +${num(st.profErgoBonus, 2)}（基础人机 × ${num(sk.profErgoPct, 1)}%/级）· 后坐参考 -${num(sk.profRecoilPct * sk.profLevel, 1)}%`
      : (sk.configLoaded ? '该武器不属于北约/华约熟练度名单，无熟练度修正' : '未检测到 SkillsExtended 配置，熟练度修正停用');
    const recoilRef = sk.profKey && sk.profLevel > 0
      ? `<span class="skill-ref">若计入后坐修正：${num(st.profVertical, 0)}/${num(st.profHorizontal, 0)}</span>` : '';
    rows.push(`<div class="skill-row">
      <span class="skill-tag">熟练度</span>
      <span class="skill-main">${profText}</span>
      ${recoilRef}
      <label class="skill-toggle" title="默认关闭；开启后主数值、方案对比和保存前校验都按含熟练度后坐修正计算">
        <input type="checkbox" id="optProfRecoil" ${S.applyProfRecoil ? 'checked' : ''} ${(!sk.profKey || sk.profLevel <= 0) ? 'disabled' : ''} />
        <span>应用熟练度后坐修正（主数值）</span>
      </label>
    </div>`);
    if (sk.weaponSkillId) {
      const label = WEAPON_SKILL_LABEL[sk.weaponSkillId] || sk.weaponSkillId;
      rows.push(`<div class="skill-row">
        <span class="skill-tag">原版技能</span>
        <span class="skill-main">${esc(label)} Lv.${sk.weaponSkillLevel} · 仅实战生效，不计入主数值</span>
        <details class="skill-details">
          <summary>实战预估（每级 -10% 后坐 / +0.2% 人机）</summary>
          <div class="skill-combat">后坐 ${num(st.combatVertical, 0)}/${num(st.combatHorizontal, 0)} · 人机 ${num(st.combatErgo, 2)}（-${num(sk.combatRecoilPct, 0)}% / +${num(sk.combatErgoPct, 1)}%）</div>
        </details>
      </div>`);
    }
    if (st.foldedAvailable) {
      rows.push(`<div class="folded-note">${icon('info')}枪托折叠参考：后坐 ${num(st.foldedVertical, 0)}/${num(st.foldedHorizontal, 0)}（枪托后坐不计）；主数值按展开计算。</div>`);
    }
    el.innerHTML = rows.join('');
  }

  function renderStatus() {
    const el = $('statusLine');
    if (!S.detail) { el.innerHTML = ''; return; }
    const ev = S.evaluation;
    const chips = [];
    if (!ev) {
      chips.push('<span class="status-chip">计算中…</span>');
    } else {
      chips.push(ev.valid ? `<span class="status-chip ok">${icon('save')}结构合法</span>` : `<span class="status-chip bad">${icon('warn')}结构不完整</span>`);
      chips.push(ev.hasSilencer ? `<span class="status-chip warn">${icon('slot-muzzle')}消音器 已安装</span>` : `<span class="status-chip">${icon('slot-muzzle')}消音器 未安装</span>`);
      const opt = ev.optional || {};
      const names = { magazine: '弹匣', optic: '瞄具', tactical: '战术', foregrip: '前握把', bipod: '两脚架' };
      for (const k of Object.keys(names)) chips.push(`<span class="status-chip">${names[k]} ${opt[k] ? '已装' : '空'}</span>`);
      if (ev.overweight) chips.push(`<span class="status-chip bad">${icon('weight')}超过重量上限</span>`);
      if (S.loadedReadOnly) chips.push(`<span class="status-chip warn">${icon('lock')}只读模板 · 另存为新预设</span>`);
      const missing = ev.missingRequired || [];
      if (missing.length) {
        const pretty = missing.map((x) => {
          const parts = String(x).split(' / ');
          return parts.length > 1 ? parts[parts.length - 1].replace(/^mod_/, '') + '（' + slotLabel(parts[parts.length - 1]) + '）' : x;
        });
        chips.push(`<span class="status-chip bad">${icon('warn')}缺少必需件 ${missing.length} 项：${esc(pretty.slice(0, 3).join('；'))}${missing.length > 3 ? '…' : ''}</span>`);
      }
      const errs = (ev.errors || []).slice(0, 2);
      if (errs.length) chips.push('<span class="status-chip bad">' + esc(errs.join('；')) + '</span>');
    }
    el.innerHTML = chips.join('');
  }

  async function evaluateNow() {
    if (!S.selectedTpl || !S.tree) return;
    const seq = ++S.evalSeq;
    try {
      const res = await api('/evaluate', { method: 'POST', body: JSON.stringify({ weaponTpl: S.selectedTpl, tree: S.tree, options: S.options, profileId: S.profileId, applyProfRecoil: S.applyProfRecoil }) });
      if (seq !== S.evalSeq) return;
      S.evaluation = res;
      renderStats();
      renderStatus();
      renderSlotTree();
      if (S.gunsmithTask || S.gunsmithCustom) refreshGunsmithCheck();
    } catch (e) {
      if (seq !== S.evalSeq) return;
      renderStatus();
      toast(e.message, true);
    }
  }

  // ---------- slot tree ----------
  function renderSlotTree() {
    if (!S.detail || !S.tree) { $('slotTree').innerHTML = ''; return; }
    const html = [];
    function visit(node, path, depth) {
      const item = itemOf(node.tpl);
      const slots = (item && item.slots) || [];
      for (const slot of slots) {
        const child = (node.mods || {})[slot.name];
        const indent = depth > 0 ? '  '.repeat(depth) + '└ ' : '';
        const pathJson = JSON.stringify(path);
        const sIcon = icon(slotIcon(slot.name));
        const req = slot.required ? '<span class="req" title="必需槽位">*</span>' : '';
        if (child) {
          const ci = itemOf(child.tpl);
          html.push(`<div class="slot-row">
            <span class="slot-indent">${esc(indent)}</span>
            <span class="slot-icon">${sIcon}</span>
            <span class="slot-name" title="${esc(slot.name)}">${esc(slotLabel(slot.name))}${req}</span>
            <span class="slot-part"><span class="part-name" title="${esc(ci ? ci.name : child.tpl)}">${esc(ci ? ci.name : child.tpl)}</span><span class="slot-stats">${statChips(ci, true)}</span></span>
            <span class="slot-actions">
              <button class="btn tiny ghost" data-slot-action="pick" data-path="${esc(pathJson)}" data-slot="${esc(slot.name)}" data-parent="${esc(node.tpl)}">${icon('swap')}更换</button>
              <button class="btn tiny ghost" data-slot-action="remove" data-path="${esc(pathJson)}" data-slot="${esc(slot.name)}" title="卸下该配件">${icon('remove')}卸下</button>
            </span>
          </div>`);
          visit(child, path.concat([slot.name]), depth + 1);
        } else {
          html.push(`<div class="slot-row ${slot.required ? 'required-empty' : ''}">
            <span class="slot-indent">${esc(indent)}</span>
            <span class="slot-icon">${sIcon}</span>
            <span class="slot-name" title="${esc(slot.name)}">${esc(slotLabel(slot.name))}${req}</span>
            <span class="slot-part empty"><span class="part-name">空${slot.required ? '（必需）' : ''}</span></span>
            <span class="slot-actions">
              <button class="btn tiny ghost" data-slot-action="pick" data-path="${esc(pathJson)}" data-slot="${esc(slot.name)}" data-parent="${esc(node.tpl)}">${icon('swap')}安装</button>
            </span>
          </div>`);
        }
      }
    }
    visit(S.tree, [], 0);
    $('slotTree').innerHTML = html.join('') || '<div class="side-empty">该武器没有可编辑槽位。</div>';
  }

  function onSlotAction(ev) {
    const btn = ev.target.closest('[data-slot-action]');
    if (!btn) return;
    const action = btn.dataset.slotAction;
    const path = JSON.parse(btn.dataset.path || '[]');
    const slotName = btn.dataset.slot;
    if (action === 'pick') {
      openPicker(path, slotName, btn.dataset.parent || '');
    } else if (action === 'remove') {
      S.tree = setAt(S.tree, path, slotName, null);
      S.proposals = [];
      S.selectedProposal = -1;
      renderProposals();
      renderSlotTree();
      evaluateNow();
    }
  }

  function findSlotDef(parentTpl, slotName) {
    const item = itemOf(parentTpl);
    if (!item) return null;
    return (item.slots || []).find((s) => s.name === slotName) || null;
  }

  function openPicker(path, slotName, parentTpl) {
    S.picker = { path, slotName, parentTpl, search: '' };
    $('partSearch').value = '';
    renderPicker();
    switchTab('parts');
  }

  function renderPicker() {
    if (!S.picker) {
      $('partEmpty').classList.remove('hidden');
      $('partPicker').classList.add('hidden');
      return;
    }
    $('partEmpty').classList.add('hidden');
    $('partPicker').classList.remove('hidden');
    const parent = itemOf(S.picker.parentTpl);
    const slot = findSlotDef(S.picker.parentTpl, S.picker.slotName);
    if (!slot) { $('partList').innerHTML = '<div class="side-empty">找不到该槽位定义。</div>'; return; }
    $('pickerParent').textContent = parent ? parent.name : S.picker.parentTpl;
    $('pickerSlot').textContent = slotLabel(slot.name) + (slot.required ? ' · 必需' : ' · 可选');
    const current = (function () {
      let node = S.tree;
      for (const step of S.picker.path) { if (!node || !node.mods || !node.mods[step]) return null; node = node.mods[step]; }
      return node && node.mods ? node.mods[slot.name] || null : null;
    })();
    const currentTpl = current ? current.tpl : null;
    $('pickerClearBtn').classList.toggle('hidden', !currentTpl);

    const excluded = new Set(slot.excluded || []);
    const q = (S.picker.search || '').toLowerCase();
    let candidates = (slot.allowed || []).filter((tpl) => tpl !== currentTpl && !excluded.has(tpl)).map(itemOf).filter(Boolean);
    candidates = candidates.filter((it) => !it.classKey);
    if (q) candidates = candidates.filter((it) => (it.name + ' ' + it.shortName + ' ' + it.tpl).toLowerCase().includes(q));
    candidates.sort((a, b) => String(a.name).localeCompare(String(b.name), 'zh-CN'));
    const total = candidates.length;
    const shown = candidates.slice(0, 120);
    $('partList').innerHTML = shown.map((it) => `
      <button class="part-card" data-part-tpl="${esc(it.tpl)}">
        <span class="p-name">${esc(it.name)}${it.silencer ? ' <span class="tag score">消音器</span>' : ''}</span>
        <span class="p-stats">${statChips(it, false)}</span>
      </button>`).join('') + (total > shown.length ? `<div class="side-empty">还有 ${total - shown.length} 项，请用搜索缩小范围。</div>` : '') || '<div class="side-empty">没有兼容配件。</div>';
  }

  function applyPart(tpl) {
    if (!S.picker) return;
    const child = tpl ? { tpl, mods: {} } : null;
    S.tree = setAt(S.tree, S.picker.path, S.picker.slotName, child);
    S.proposals = [];
    S.selectedProposal = -1;
    S.picker = null;
    renderProposals();
    renderPicker();
    renderSlotTree();
    switchTab('plans');
    evaluateNow();
  }

  // ---------- proposals ----------
  async function generate() {
    if (S.busy || !S.selectedTpl) return;
    if (S.detail && S.detail.unsolvable) { toast('该武器结构无解：存在无法填满的必需槽位', true); return; }
    S.busy = true;
    const btn = $('generateBtn');
    btn.disabled = true;
    const old = btn.innerHTML;
    btn.innerHTML = icon('refresh') + '生成中…';
    try {
      const res = await api('/generate', { method: 'POST', body: JSON.stringify({ weaponTpl: S.selectedTpl, options: S.options, profileId: S.profileId, applyProfRecoil: S.applyProfRecoil }) });
      S.proposals = res.proposals || [];
      S.selectedProposal = -1;
      renderProposals();
      switchTab('plans');
      if (S.proposals.length) await selectProposal(0);
      else toast('没有生成任何方案', true);
    } catch (e) {
      toast(e.message, true);
    } finally {
      S.busy = false;
      btn.disabled = false;
      btn.innerHTML = old;
      renderSaveBox();
    }
  }

  async function selectProposal(index) {
    const p = S.proposals[index];
    if (!p) return;
    S.selectedProposal = index;
    S.tree = clone(p.tree);
    S.editingId = null;
    S.activePresetId = null;
    S.loadedReadOnly = false;
    S.name = p.suggestedName || '';
    S.nameTouched = false;
    renderWeaponList();
    renderProposals();
    renderSaveBox();
    renderSlotTree();
    await evaluateNow();
  }

  function renderProposals() {
    const has = S.proposals && S.proposals.length > 0;
    $('planEmpty').classList.toggle('hidden', has);
    if (!has) { $('proposalList').innerHTML = ''; return; }
    $('proposalList').innerHTML = S.proposals.map((p, i) => `
      <div class="proposal ${i === S.selectedProposal ? 'selected' : ''}" data-proposal="${i}">
        <div class="proposal-head"><strong>${esc(p.label)}</strong><span class="variant">${esc(p.variantName)}</span></div>
        <div class="proposal-desc">${esc(p.description)}</div>
        <div class="proposal-stats">
          <span class="pstat">人机 <b>${num(p.stats.ergo, 2)}</b></span>
          <span class="pstat">后坐 <b>${num(p.stats.vertical, 0)}/${num(p.stats.horizontal, 0)}</b></span>
          <span class="pstat">MOA <b>${num(p.stats.moa, 2)}</b></span>
          <span class="pstat">初速 <b>${num(p.stats.velocity, 0)}</b></span>
          <span class="pstat">重量 <b>${num(p.stats.weight, 3)}</b></span>
          <span class="pstat">配件 <b>${(p.parts || []).length}</b></span>
        </div>
      </div>`).join('');
  }

  // ---------- gunsmith tasks (0.0.4-alpha) ----------
  const GUN_CATS = {
    '550aa4cd4bdc2dd8348b456c': '消音器',
    '55818b164bdc2ddc698b456c': '战术组合设备',
    '55818af64bdc2d5b648b4570': '前握把'
  };

  async function loadGunsmithTasks() {
    try {
      const data = await api('/gunsmith/tasks');
      S.gunsmithTasks = data.tasks || [];
      S.gunsmithQuestTotal = data.quests || 0;
      renderGunsmith();
    } catch (e) {
      $('gunsmithList').innerHTML = '<div class="side-empty">' + esc(e.message) + '</div>';
    }
  }

  function constraintChips(task) {
    const c = task.constraints || {};
    const chips = [];
    if (c.ergoMin != null) chips.push('人机 ≥ ' + num(c.ergoMin, 0));
    if (c.recoilTotalMax != null) chips.push('总后坐 ≤ ' + num(c.recoilTotalMax, 0));
    if (c.weightMax != null) chips.push('重量 ≤ ' + num(c.weightMax, 2) + ' kg');
    if (c.magCapMin != null) chips.push('弹匣 ≥ ' + c.magCapMin + ' 发');
    if (c.magCapMax != null) chips.push('弹匣 ≤ ' + c.magCapMax + ' 发');
    if (c.widthMin != null) chips.push('宽 ≥ ' + c.widthMin + ' 格');
    if (c.widthMax != null) chips.push('宽 ≤ ' + c.widthMax + ' 格');
    if (c.heightMin != null) chips.push('高 ≥ ' + c.heightMin + ' 格');
    if (c.heightMax != null) chips.push('高 ≤ ' + c.heightMax + ' 格');
    const reqItems = task.requiredItems || [];
    if (reqItems.length) chips.push('必装 ' + reqItems.length + ' 件');
    for (const cat of (task.requiredCategories || [])) chips.push('类别：' + cat.label);
    return chips;
  }

  function renderGunsmith() {
    const list = $('gunsmithList');
    if (!list) return;
    const all = S.gunsmithTasks || [];
    const q = (S.gunsmithSearch || '').toLowerCase();
    const filtered = !q ? all : all.filter((t) => {
      const hay = (t.questName + ' ' + t.weaponName + ' ' + t.variantLabel + ' ' + constraintChips(t).join(' ') + ' ' + t.weaponTpl).toLowerCase();
      return hay.includes(q);
    });
    $('gunsmithSummary').textContent = (S.gunsmithQuestTotal || 0) + ' 个任务 · ' + all.length + ' 条条件' + (q ? ' · 匹配 ' + filtered.length : '');
    if (!all.length) { list.innerHTML = '<div class="side-empty">未读取到枪匠任务（WeaponAssembly）。</div>'; return; }
    if (!filtered.length) { list.innerHTML = '<div class="side-empty">没有匹配的枪匠任务。</div>'; return; }
    list.innerHTML = filtered.map((t) => {
      const active = S.gunsmithTask && S.gunsmithTask.id === t.id;
      const chips = constraintChips(t);
      const reqItems = t.requiredItems || [];
      const pass = t.baselinePass, total = t.checkCount;
      const badgeCls = pass === total ? 'badge good' : (pass === 0 ? 'badge' : 'badge warn');
      return `<div class="build-card gunsmith-card ${active ? 'active' : ''}">
        <div class="b-top">
          <div>
            <div class="b-name">${esc(t.questName)}${t.variantLabel ? ' · ' + esc(t.variantLabel) : ''}</div>
            <div class="b-sub">${esc(t.weaponName)} · 裸枪已过 ${pass}/${total} 项</div>
          </div>
          <span class="${badgeCls}">${pass === total ? '裸枪达标' : '需改装'}</span>
        </div>
        <div class="g-chips">${chips.map((x) => `<span class="tag">${esc(x)}</span>`).join('')}</div>
        ${reqItems.length ? `<div class="g-req">${reqItems.map((x) => `<span class="tag">${esc(x.name)}</span>`).join('')}</div>` : ''}
        <div class="b-actions">
          <button class="btn tiny primary" data-gs-action="solve" data-id="${esc(t.id)}">${icon('play')}生成达标方案</button>
          <button class="btn tiny ghost" data-gs-action="load" data-id="${esc(t.id)}">${icon('swap')}编辑器打开</button>
        </div>
      </div>`;
    }).join('');
  }

  function currentGunsmithPayload(extra) {
    const p = Object.assign({}, extra || {});
    if (S.gunsmithTask) p.taskId = S.gunsmithTask.id;
    else if (S.gunsmithCustom) { p.weaponTpl = S.gunsmithCustom.weaponTpl; p.constraints = S.gunsmithCustom.constraints; }
    else return null;
    return p;
  }

  function renderGunsmithBox() {
    const el = $('gunsmithBox');
    if (!el) return;
    const active = S.gunsmithTask || S.gunsmithCustom;
    el.classList.toggle('hidden', !active);
    if (!active) { el.innerHTML = ''; return; }
    const title = S.gunsmithTask
      ? (S.gunsmithTask.questName + (S.gunsmithTask.variantLabel ? ' · ' + S.gunsmithTask.variantLabel : '') + ' · ' + S.gunsmithTask.weaponName)
      : ('自定义条件 · ' + (S.gunsmithCustom.weaponName || S.gunsmithCustom.weaponTpl));
    const notes = [];
    if (S.gunsmithTask && S.gunsmithTask.notes && S.gunsmithTask.notes.length) notes.push(...S.gunsmithTask.notes);
    const checks = (S.gunsmithCheck && S.gunsmithCheck.checks) || (S.gunsmithSolution && S.gunsmithSolution.checks) || [];
    const passCount = checks.filter((c) => c.pass).length;
    const allPass = checks.length > 0 && passCount === checks.length;
    const sol = S.gunsmithSolution;
    const rows = checks.map((c) => {
      const gapText = c.pass ? '通过' : ('差 ' + num(c.gap, c.key === 'weight' ? 3 : 1));
      return `
      <div class="gs-row ${c.pass ? 'ok' : 'bad'}">
        <span class="gs-state">${icon(c.pass ? 'save' : 'warn')}</span>
        <span class="gs-text">${esc(c.display)}</span>
        <span class="gs-gap">${esc(gapText)}</span>
      </div>`;
    }).join('');
    el.innerHTML = `
      <div class="gs-head">
        <div>
          <div class="eyebrow">枪匠任务约束 · 任务口径：基础数值（不含技能）</div>
          <h3>${esc(title)}</h3>
        </div>
        <div class="gs-head-actions">
          <button class="btn tiny ghost" data-gs-box-action="exit">退出任务</button>
        </div>
      </div>
      <div class="gs-sub">已满足 ${passCount}/${checks.length} 项${sol ? ` · 方案评分余量 ${num(sol.margin, 2)}${sol.folded ? ' · 折叠' : ''}` : ''}</div>
      <div class="gs-checks">${rows || '<div class="side-empty">正在校验当前配件…</div>'}</div>
      ${notes.length || (sol && sol.conflicts > 0) ? `<div class="gs-notes">${notes.map((n) => `<div>${icon('info')}${esc(n)}</div>`).join('')}${sol && sol.conflicts > 0 ? `<div>${icon('warn')}当前方案仍有 ${sol.conflicts} 处配件冲突，请在槽位中手动更换冲突配件。</div>` : ''}</div>` : ''}
      <div class="gs-actions">
        <button class="btn primary" id="gunsmithSolveBtn" data-gs-box-action="solve" ${S.gunsmithBusy ? 'disabled' : ''}>${icon('play')}${S.gunsmithBusy ? '求解中…' : '生成达标方案'}</button>
        <span class="gs-hint">${allPass ? '当前配件已满足全部条件，可直接保存。' : '未通过项按差值显示；不可行时返回最接近的方案。'}</span>
      </div>`;
  }

  async function setGunsmithTask(task) {
    S.gunsmithTask = task;
    S.gunsmithCustom = null;
    S.gunsmithSolution = null;
    S.gunsmithCheck = null;
    renderGunsmith();
    renderGunsmithBox();
    await refreshGunsmithCheck();
  }

  async function refreshGunsmithCheck() {
    if (!S.tree || !(S.gunsmithTask || S.gunsmithCustom)) return;
    const payload = currentGunsmithPayload({ tree: S.tree });
    if (!payload) return;
    const seq = ++S.gunsmithSeq;
    try {
      const res = await api('/gunsmith/check', { method: 'POST', body: JSON.stringify(payload) });
      if (seq !== S.gunsmithSeq) return;
      S.gunsmithCheck = res;
      renderGunsmithBox();
    } catch (e) {
      if (seq !== S.gunsmithSeq) return;
      // Weapon tree may be struct-incomplete while editing; keep the last check quietly.
    }
  }

  async function solveGunsmith() {
    if (S.gunsmithBusy) return;
    const payload = currentGunsmithPayload({ profileId: S.profileId });
    if (!payload) { toast('请先打开一把武器或选择枪匠任务', true); return; }
    S.gunsmithBusy = true;
    renderGunsmithBox();
    try {
      const res = await api('/gunsmith/solve', { method: 'POST', body: JSON.stringify(payload) });
      if (res.error) { toast(res.error, true); return; }
      const sol = res.solution;
      if (!sol) { toast('没有找到方案', true); return; }
      S.tree = clone(sol.tree);
      S.options = optionsFromTree(sol.tree);
      S.proposals = [];
      S.selectedProposal = -1;
      S.editingId = null;
      S.activePresetId = null;
      S.loadedReadOnly = false;
      S.name = sol.suggestedName || '';
      S.nameTouched = false;
      S.gunsmithSolution = sol;
      S.gunsmithCheck = { feasible: sol.feasible, checks: sol.checks };
      syncOptionControls();
      renderWeaponList();
      renderSlotTree();
      renderProposals();
      renderSaveBox();
      renderGunsmithBox();
      switchTab('plans');
      await evaluateNow();
      if (sol.feasible) toast('已生成满足全部条件的方案');
      else toast('已生成最接近方案，仍有 ' + sol.violations + ' 项未满足', true);
    } catch (e) {
      toast(e.message, true);
    } finally {
      S.gunsmithBusy = false;
      renderGunsmithBox();
    }
  }

  function exitGunsmith() {
    S.gunsmithTask = null;
    S.gunsmithCustom = null;
    S.gunsmithCheck = null;
    S.gunsmithSolution = null;
    renderGunsmith();
    renderGunsmithBox();
  }

  function readCustomConstraints() {
    const numOrNull = (id) => {
      const v = $(id).value.trim();
      if (v === '') return null;
      const n = Number(v);
      return Number.isFinite(n) ? n : null;
    };
    const c = {};
    const set = (key, val) => { if (val != null) c[key] = val; };
    set('ergoMin', numOrNull('cgErgo'));
    set('recoilTotalMax', numOrNull('cgRecoil'));
    set('weightMax', numOrNull('cgWeight'));
    set('magCapMin', numOrNull('cgMagMin'));
    set('magCapMax', numOrNull('cgMagMax'));
    set('widthMin', numOrNull('cgWidthMin'));
    set('widthMax', numOrNull('cgWidthMax'));
    set('heightMin', numOrNull('cgHeightMin'));
    set('heightMax', numOrNull('cgHeightMax'));
    const cats = [];
    for (const id of ['cgCatSilencer', 'cgCatTactical', 'cgCatForegrip']) {
      if ($(id).checked) cats.push($(id).value);
    }
    if (cats.length) c.requiredCategories = cats;
    if (S.customReqItems.length) c.requiredItems = S.customReqItems.slice();
    return c;
  }

  async function solveCustom() {
    if (!S.selectedTpl || !S.detail) { toast('请先在左侧或任务列表中打开一把武器', true); return; }
    if (!S.tree) { S.tree = clone(S.detail.baseline); }
    const c = readCustomConstraints();
    if (!Object.keys(c).length) { toast('至少填写或勾选一项条件', true); return; }
    S.gunsmithTask = null;
    S.gunsmithCustom = { weaponTpl: S.selectedTpl, weaponName: S.detail.weapon.name, constraints: c };
    S.gunsmithSolution = null;
    S.gunsmithCheck = null;
    renderGunsmithBox();
    await solveGunsmith();
  }

  function renderCgItemResults() {
    const box = $('cgItemResults');
    if (!box) return;
    if (!S.detail) { box.innerHTML = '<div class="side-empty">先打开一把武器，再搜索可用配件。</div>'; return; }
    const q = (S.cgSearch || '').toLowerCase();
    if (!q) { box.innerHTML = ''; return; }
    const list = (S.detail.items || []).filter((it) => !it.classKey && !S.customReqItems.includes(it.tpl) &&
      ((it.name + ' ' + (it.shortName || '') + ' ' + it.tpl).toLowerCase().includes(q))).slice(0, 20);
    box.innerHTML = list.length ? list.map((it) => `<button class="part-card" data-cg-item="${esc(it.tpl)}"><span class="p-name">${esc(it.name)}</span></button>`).join('')
      : '<div class="side-empty">没有匹配的可用配件。</div>';
  }

  function renderCgSelected() {
    const el = $('cgItemSelected');
    if (!el) return;
    const items = {};
    for (const it of ((S.detail && S.detail.items) || [])) items[it.tpl] = it;
    el.innerHTML = S.customReqItems.map((tpl) => `<button class="chip active" data-cg-remove="${esc(tpl)}" title="点击移除">${esc((items[tpl] && items[tpl].name) || tpl)} ×</button>`).join('');
  }

  // ---------- save / builds ----------
  function nameValid(raw) {
    const v = String(raw || '').trim().replace(/ {2,}/g, ' ');
    if (!v) return { ok: false, name: v, msg: '名称不能为空' };
    if (v.length > 40) return { ok: false, name: v, msg: '名称最长 40 个字符' };
    if (!/^[A-Za-z0-9 -]+$/.test(v)) return { ok: false, name: v, msg: '仅允许英文字母、数字、空格和 -，不允许中文或特殊字符' };
    if (!/[A-Za-z0-9]/.test(v)) return { ok: false, name: v, msg: '至少包含一个字母或数字' };
    return { ok: true, name: v, msg: '仅允许英文字母、数字、空格和 -，最长 40 字符。' };
  }

  function renderSaveBox() {
    const show = !!(S.selectedTpl && S.tree);
    $('saveBox').classList.toggle('hidden', !show);
    if (!show) return;
    $('buildName').value = S.name || '';
    const badge = $('saveModeBadge');
    if (S.editingId) { badge.textContent = '覆盖已有预设'; badge.className = 'badge good'; }
    else { badge.textContent = '新建预设'; badge.className = 'badge'; }
    $('saveOverwriteBtn').classList.toggle('hidden', !S.editingId);
    $('saveCreateBtn').disabled = !S.selectedTpl || S.busy;
    $('saveOverwriteBtn').disabled = !S.editingId || S.busy;
    updateNameHint();
  }

  function updateNameHint() {
    const res = nameValid(S.name);
    const el = $('nameHint');
    const empty = !String(S.name || '').trim();
    el.textContent = empty ? '仅允许英文字母、数字、空格和 -，最长 40 字符。' : res.msg;
    el.className = 'name-hint' + (res.ok || empty ? '' : ' bad');
  }

  async function saveBuild(mode) {
    if (!S.tree || !S.selectedTpl) return;
    const res = nameValid(S.name);
    if (!res.ok) { $('nameHint').textContent = res.msg; $('nameHint').className = 'name-hint bad'; toast(res.msg, true); return; }
    if (mode === 'overwrite' && !S.editingId) return;
    S.busy = true;
    renderSaveBox();
    const notice = $('saveNotice');
    notice.textContent = '正在写入存档…'; notice.className = 'save-notice';
    try {
      const payload = { profileId: S.profileId, weaponTpl: S.selectedTpl, tree: S.tree, name: res.name, mode, targetId: mode === 'overwrite' ? S.editingId : '' };
      const out = await api('/builds', { method: 'POST', body: JSON.stringify(payload) });
      S.editingId = out.build.id;
      S.activePresetId = out.build.id;
      S.loadedReadOnly = false;
      S.name = out.build.name;
      S.nameTouched = true;
      await loadBuilds();
      await loadWeapons();
      renderSaveBox();
      notice.textContent = '已保存到存档。回游戏后请重开改枪界面或重新登录以刷新列表。' + (out.backup ? ' 备份：' + out.backup : '');
      notice.className = 'save-notice ok';
      toast('预设已保存：' + out.build.name);
    } catch (e) {
      notice.textContent = e.message; notice.className = 'save-notice bad';
      toast(e.message, true);
    } finally {
      S.busy = false;
      renderSaveBox();
    }
  }

  async function loadBuilds() {
    if (!S.profileId) return;
    try {
      const data = await api('/builds?profileId=' + encodeURIComponent(S.profileId));
      S.builds = data.builds || [];
      renderBuilds();
    } catch (e) {
      $('buildList').innerHTML = '<div class="side-empty">' + esc(e.message) + '</div>';
    }
  }

  function renderBuilds() {
    const all = S.builds;
    const q = (S.buildSearch || '').toLowerCase();
    const list = !q ? all : all.filter((b) => (b.name + ' ' + (b.weaponName || '') + ' ' + (b.weaponTpl || '') + ' ' + (b.sourceLabel || '')).toLowerCase().includes(q));
    $('buildsSummary').textContent = (q ? ('匹配 ' + list.length + ' / 总 ' + all.length + ' 条') : (all.length + ' 条预设')) + ' · 全部可编辑';
    if (!all.length) { $('buildList').innerHTML = '<div class="side-empty">该存档没有武器预设。</div>'; return; }
    if (!list.length) { $('buildList').innerHTML = '<div class="side-empty">没有匹配的预设。</div>'; return; }
    $('buildList').innerHTML = list.map((b) => {
      const badgeClass = b.source === 'spt' ? 'badge' : 'badge good';
      return `<div class="build-card">
        <div class="b-top">
          <div><div class="b-name">${esc(b.name)}</div><div class="b-sub">${esc(b.weaponName || b.weaponTpl || '未知武器')} · ${b.itemCount} 件</div></div>
          <span class="${badgeClass}">${esc(b.sourceLabel)}</span>
        </div>
        <div class="b-actions">
          <button class="btn tiny ghost" data-build-action="load" data-id="${esc(b.id)}">${icon('swap')}加载</button>
          <button class="btn tiny ghost" data-build-action="code" data-id="${esc(b.id)}">${icon('copy')}改枪码</button>
          <button class="btn tiny ghost" data-build-action="rename" data-id="${esc(b.id)}">改名</button>
          <button class="btn tiny danger" data-build-action="delete" data-id="${esc(b.id)}">${icon('trash')}删除</button>
        </div>
      </div>`;
    }).join('');
  }

  async function loadBuild(b) {
    if (!b || !b.tree) { toast('该预设没有可读取的配件树', true); return; }
    if (!S.detail || S.selectedTpl !== b.weaponTpl) {
      await openWeapon(b.weaponTpl);
    }
    S.tree = clone(b.tree);
    S.options = optionsFromTree(b.tree);
    S.proposals = [];
    S.selectedProposal = -1;
    S.name = b.name;
    S.nameTouched = true;
    S.loadedReadOnly = false;
    S.editingId = b.id;
    S.activePresetId = b.id;
    S.picker = null;
    renderWeaponList();
    syncOptionControls();
    renderProposals();
    renderSlotTree();
    renderSaveBox();
    renderPicker();
    switchTab('plans');
    await evaluateNow();
  }

  async function onBuildAction(ev) {
    const btn = ev.target.closest('[data-build-action]');
    if (!btn) return;
    const b = S.builds.find((x) => x.id === btn.dataset.id);
    if (!b) return;
    const action = btn.dataset.buildAction;
    if (action === 'load') {
      await loadBuild(b);
      toast('已加载预设到编辑器');
    } else if (action === 'code') {
      await loadBuild(b);
      await evaluateNow();
      const code = (S.evaluation && S.evaluation.code) || '';
      if (!code) { toast('无法生成改枪码', true); return; }
      showCodeModal(code, b.name);
    } else if (action === 'rename') {
      const next = window.prompt('新的预设名称（仅英文字母、数字、空格和 -，最长 40 字符）', b.name);
      if (next == null) return;
      const chk = nameValid(next);
      if (!chk.ok) { toast(chk.msg, true); return; }
      try {
        await api('/builds/' + encodeURIComponent(b.id), { method: 'PATCH', body: JSON.stringify({ profileId: S.profileId, name: chk.name }) });
        if (S.editingId === b.id) S.name = chk.name;
        await loadBuilds();
        await loadWeapons();
        renderSaveBox();
        toast('已改名：' + chk.name);
      } catch (e) { toast(e.message, true); }
    } else if (action === 'delete') {
      if (!window.confirm('确定删除预设“' + b.name + '”吗？操作前会自动备份。')) return;
      try {
        await api('/builds/' + encodeURIComponent(b.id) + '?profileId=' + encodeURIComponent(S.profileId), { method: 'DELETE' });
        if (S.editingId === b.id) { S.editingId = null; S.loadedReadOnly = false; }
        if (S.activePresetId === b.id) S.activePresetId = null;
        await loadBuilds();
        await loadWeapons();
        renderSaveBox();
        toast('已删除：' + b.name);
      } catch (e) { toast(e.message, true); }
    }
  }

  // ---------- modal / tabs ----------
  function showCodeModal(code, name) {
    $('modalTitle').textContent = '改枪码 · ' + (name || '');
    $('modalDesc').textContent = '复制后可在游戏内 WeaponBuildMaster 的导入界面使用；需先选中对应武器。';
    $('modalText').value = code;
    $('modal').classList.remove('hidden');
    $('modalText').select();
  }

  async function copyModalCode() {
    const text = $('modalText').value;
    try { await navigator.clipboard.writeText(text); toast('改枪码已复制'); }
    catch { $('modalText').select(); document.execCommand('copy'); toast('改枪码已复制'); }
  }

  function switchTab(name) {
    S.activeTab = name;
    document.querySelectorAll('.tab').forEach((b) => b.classList.toggle('active', b.dataset.tab === name));
    ['plans', 'parts', 'builds', 'gunsmith'].forEach((k) => $('tab-' + k).classList.toggle('hidden', k !== name));
  }

  function resetTree(tree, options) {
    S.tree = clone(tree);
    S.options = options || defaultOptionsFor(S.detail);
    S.proposals = [];
    S.selectedProposal = -1;
    S.editingId = null;
    S.activePresetId = null;
    S.loadedReadOnly = false;
    S.name = '';
    S.nameTouched = false;
    S.picker = null;
    syncOptionControls();
    renderWeaponList();
    renderProposals();
    renderSlotTree();
    renderSaveBox();
    renderPicker();
    switchTab('plans');
    return evaluateNow();
  }

  function bindEvents() {
    $('profileSelect').addEventListener('change', onProfileChange);
    $('weaponSearch').addEventListener('input', (e) => { S.search = e.target.value.trim(); renderWeaponList(); });
    $('weaponSort').addEventListener('change', (e) => { S.sort = e.target.value; renderWeaponList(); });
    $('classChips').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-class]'); if (!btn) return;
      S.classFilter = btn.dataset.class; renderChips(); renderWeaponList();
    });
    $('weaponList').addEventListener('click', async (e) => {
      const card = e.target.closest('[data-tpl]'); if (!card) return;
      const presetId = card.dataset.presetId;
      if (presetId) {
        let b = S.builds.find((x) => x.id === presetId);
        if (!b) { await loadBuilds(); b = S.builds.find((x) => x.id === presetId); }
        if (b) await loadBuild(b); else toast('该预设已不存在', true);
      } else {
        openWeapon(card.dataset.tpl);
      }
    });
    $('slotTree').addEventListener('click', onSlotAction);
    $('skillPanel').addEventListener('change', (e) => {
      if (e.target && e.target.id === 'optProfRecoil') {
        S.applyProfRecoil = !!e.target.checked;
        evaluateNow();
      }
    });
    $('optSuppressor').addEventListener('change', () => readOptionControls(true));
    for (const [, id] of OPTIONAL_FIELDS) $(id).addEventListener('change', () => readOptionControls(true));
    $('maxWeight').addEventListener('input', () => {
      clearTimeout(S.weightTimer);
      S.weightTimer = setTimeout(() => readOptionControls(true), 260);
    });
    $('generateBtn').addEventListener('click', generate);
    $('resetBareBtn').addEventListener('click', async () => {
      if (!S.detail) return;
      await resetTree(S.detail.baseline, defaultOptionsFor(S.detail));
      toast('已恢复裸枪');
    });
    $('applyFactoryBtn').addEventListener('click', async () => {
      if (!S.detail) return;
      const factory = S.detail.factory;
      if (!factory || !factory.mods || Object.keys(factory.mods).length === 0) { toast('该武器没有原厂预设', true); return; }
      await resetTree(factory, optionsFromTree(factory));
      toast('已套用原厂预设');
    });
    $('proposalList').addEventListener('click', (e) => {
      const el = e.target.closest('[data-proposal]'); if (el) selectProposal(Number(el.dataset.proposal));
    });
    $('buildName').addEventListener('input', (e) => {
      S.name = e.target.value; S.nameTouched = true; updateNameHint();
    });
    $('saveCreateBtn').addEventListener('click', () => saveBuild('create'));
    $('saveOverwriteBtn').addEventListener('click', () => saveBuild('overwrite'));
    $('partSearch').addEventListener('input', (e) => {
      if (!S.picker) return; S.picker.search = e.target.value.trim(); renderPicker();
    });
    $('partList').addEventListener('click', (e) => {
      const card = e.target.closest('[data-part-tpl]'); if (card) applyPart(card.dataset.partTpl);
    });
    $('pickerClearBtn').addEventListener('click', () => applyPart(null));
    $('refreshBuildsBtn').addEventListener('click', loadBuilds);
    $('buildList').addEventListener('click', onBuildAction);
    $('refreshGunsmithBtn').addEventListener('click', loadGunsmithTasks);
    $('gunsmithSearch').addEventListener('input', (e) => { S.gunsmithSearch = e.target.value.trim(); renderGunsmith(); });
    $('gunsmithList').addEventListener('click', async (e) => {
      const btn = e.target.closest('[data-gs-action]'); if (!btn) return;
      const task = S.gunsmithTasks.find((t) => t.id === btn.dataset.id);
      if (!task) return;
      if (btn.dataset.gsAction === 'load') {
        await openWeapon(task.weaponTpl);
        await setGunsmithTask(task);
        toast('已打开任务武器：' + task.weaponName);
      } else if (btn.dataset.gsAction === 'solve') {
        await openWeapon(task.weaponTpl);
        await setGunsmithTask(task);
        await solveGunsmith();
      }
    });
    $('gunsmithBox').addEventListener('click', async (e) => {
      const btn = e.target.closest('[data-gs-box-action]'); if (!btn) return;
      if (btn.dataset.gsBoxAction === 'exit') exitGunsmith();
      else if (btn.dataset.gsBoxAction === 'solve') await solveGunsmith();
    });
    $('cgSolveBtn').addEventListener('click', solveCustom);
    $('cgItemSearch').addEventListener('input', (e) => { S.cgSearch = e.target.value.trim(); renderCgItemResults(); });
    $('cgItemResults').addEventListener('click', (e) => {
      const card = e.target.closest('[data-cg-item]'); if (!card) return;
      const tpl = card.dataset.cgItem;
      if (!S.customReqItems.includes(tpl)) S.customReqItems.push(tpl);
      S.cgSearch = '';
      $('cgItemSearch').value = '';
      renderCgSelected();
      renderCgItemResults();
    });
    $('cgItemSelected').addEventListener('click', (e) => {
      const chip = e.target.closest('[data-cg-remove]'); if (!chip) return;
      S.customReqItems = S.customReqItems.filter((x) => x !== chip.dataset.cgRemove);
      renderCgSelected();
      renderCgItemResults();
    });
    if ($('buildSearch')) $('buildSearch').addEventListener('input', (e) => { S.buildSearch = e.target.value.trim(); renderBuilds(); });
    document.querySelectorAll('.tab').forEach((b) => b.addEventListener('click', () => switchTab(b.dataset.tab)));
    $('modalClose').addEventListener('click', () => $('modal').classList.add('hidden'));
    $('modal').addEventListener('click', (e) => { if (e.target === $('modal')) $('modal').classList.add('hidden'); });
    $('modalCopy').addEventListener('click', copyModalCode);
  }

  document.addEventListener('DOMContentLoaded', init);
})();
