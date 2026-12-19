/* Your AI assistant: what you want to see, what it may do, and the rules behind it, with a live preview of how today's
   messages would be sorted into Focused, Other and Spam. */
(function (A) {
  const esc = A.esc, I = A.icon, E = A.Engine;
  const EV_OPTS = { fundraising: ['traction', 'round', 'deck', 'team'], partnership: ['audience', 'mutual_value', 'timeline'], intro: ['context'], press: ['outlet', 'deadline', 'topic'], advisory: ['topic', 'time', 'fee', 'confidentiality'], sales: ['icp', 'integration', 'roi', 'reference'], recruiting: ['comp', 'remote', 'teamstage'], support: ['context'], other: ['context'] };
  const SECS = [['instructions', 'chat', 'What you want to see'], ['autonomy', 'spark', 'What it may do'], ['vip', 'star', 'VIPs and blocked topics'], ['categories', 'filter', 'Kinds of messages'], ['topics', 'target', 'Industries'], ['stages', 'globe', 'Geography'], ['templates', 'layers', 'Starting point'], ['thresholds', 'sliders', 'How strict'], ['evidence', 'check', 'What it asks for'], ['availability', 'clock', 'Availability'], ['privacy', 'lock', 'Privacy and data']];
  // Where a message would land: the folders people see in Messaging.
  const FOLDER = { high: 'Focused', medium: 'Focused', low: 'Other', declined: 'Other', blocked: 'Spam' };
  const VIP_SUGGEST = ['daniel-kovac', 'hannah-schulz', 'sofia-marin', 'tomas-herrera', 'omar-haddad'];
  const P = function () { return A.S.policy; };

  function sw(id, key, on, disabled) {
    return '<label class="switch" for="' + id + '"><input type="checkbox" id="' + id + '" data-ch="pol-sw" data-k="' + key + '"' + (on ? ' checked' : '') + (disabled ? ' disabled' : '') + '><span class="trk"></span><span class="sw-t">' + (on ? 'On' : 'Off') + '</span></label>';
  }
  function row(title, sub, ctrl) { return '<div class="setrow"><div class="setrow__t"><b>' + title + '</b><span>' + sub + '</span></div>' + ctrl + '</div>'; }
  function get(path) { return path.split('.').reduce(function (o, k) { return o && o[k]; }, P()); }
  function set(path, v) { const ks = path.split('.'), last = ks.pop(); ks.reduce(function (o, k) { return o[k]; }, P())[last] = v; }

  const CARDS = {
    instructions: function () {
      const p = P(), a = p.autonomy;
      const note = !A.live ? 'In this demo the rules below decide. On the live network your AI assistant also reads this text.'
        : A.Live.ai ? (A.Live.aiShares ? 'The AI runs on Google’s free plan: Google may use this text and the messages you get to improve its products, and people there may read them. Leave out anything confidential. <a class="link" href="#privacy">Privacy policy</a>' : '') : 'This server has no language model connected yet, so for now only the rules below decide. Your text is saved and used as soon as there is one.';
      return '<section class="card sec" id="pc-instructions"><div class="sec__h"><h2>What you want to see</h2></div>' +
        '<p class="small muted" style="margin-bottom:12px">Anyone can message you, and every message arrives. Tell your AI assistant what matters to you, in any language: it puts those messages in Focused and the rest in Other. People who write to you never see this.</p>' +
        '<label class="sr" for="pol-inst">What you want to see</label><textarea class="textarea" id="pol-inst" rows="5" maxlength="1500" data-ch="pol-inst" data-in="pol-inst" placeholder="For example: Pass on anyone who wants to buy or asks about delivery. I’m looking for a packaging supplier until March. No agencies, no crypto. If someone offers software, ask what it costs first.">' + esc(p.instructions || '') + '</textarea>' +
        '<div class="row between small muted" style="margin-top:4px"><span></span><span class="num" id="pol-inst-n">' + (p.instructions || '').length + ' / 1,500</span></div>' +
        (note ? '<div class="note" style="margin-top:8px">' + I('info') + '<div class="small">' + note + '</div></div>' : '') +
        '<div style="margin-top:8px">' + row('Let my AI assistant read and sort', 'It reads messages from people you don’t know and weighs them against your words. Kinds you closed, blocked topics and blocked people always win. When this is off, only the rules below sort.', sw('sw-ai', 'autonomy.aiDecides', a.aiDecides !== false)) + '</div></section>';
    },
    templates: function () {
      const cur = P().template;
      return '<section class="card sec" id="pc-templates"><div class="sec__h"><h2>Starting point</h2><span class="small muted">Current: ' + esc(A.templates[cur].name) + '</span></div><p class="small muted" style="margin-bottom:12px">Pick what fits you best. It sets the kinds of messages you welcome and what your assistant asks for. Your industries, VIPs and blocked topics stay as they are.</p><div class="tpl-grid">' +
        Object.keys(A.templates).map(function (k) { const t = A.templates[k]; return '<button class="tpl' + (k === cur ? ' is-on' : '') + '" data-act="pol-tpl" data-k="' + k + '" aria-pressed="' + (k === cur) + '"><span class="tpl__ic">' + I(t.icon) + '</span><span><b>' + esc(t.name) + '</b><span>' + esc(t.desc) + '</span></span></button>'; }).join('') + '</div></section>';
    },
    topics: function () {
      const p = P();
      return '<section class="card sec" id="pc-topics"><div class="sec__h"><h2>Industries you’re open to</h2></div><p class="small muted" style="margin-bottom:12px">Messages about these industries are more likely to land in Focused.</p>' +
        '<div class="pills">' + (p.openTo.length ? p.openTo.map(function (t) { return '<span class="tag tag--accent tag--x">' + esc(t) + '<button data-act="topic-rm" data-v="' + esc(t) + '" aria-label="Remove ' + esc(t) + '">' + I('x', 'ico-16') + '</button></span>'; }).join('') : '<span class="small muted">No industries. Every message counts as a match.</span>') + '</div>' +
        '<div class="row wrap" style="margin-top:12px;gap:6px"><span class="small muted">Add:</span>' + A.TOPICS.filter(function (t) { return p.openTo.indexOf(t) < 0; }).map(function (t) { return '<button class="pill" data-act="topic-add" data-v="' + esc(t) + '">' + I('plus', 'ico-16') + esc(t) + '</button>'; }).join('') + '</div>' +
        (p.template === 'investor' || p.thesisHardFilter ? '<div style="margin-top:16px;border-top:1px solid var(--line);padding-top:4px">' + row('Funding requests outside my industries go to Other', 'Requests for investment that match none of your industries never land in Focused.', sw('sw-thesis', 'thesisHardFilter', p.thesisHardFilter)) + '</div>' : '') + '</section>';
    },
    stages: function () {
      const p = P();
      return '<section class="card sec" id="pc-stages"><div class="sec__h"><h2>Geography</h2></div><div class="stack-16">' +
        '<div class="field"><span class="label">Geographies</span><div class="pills">' + A.GEOS.map(function (g) { const on = p.geo.indexOf(g) >= 0; return '<button class="pill' + (on ? ' is-on' : '') + '" aria-pressed="' + on + '" data-act="geo-t" data-v="' + g + '">' + (on ? I('check', 'ico-16') : '') + g + '</button>'; }).join('') + '</div></div>' +
        '</div></section>';
    },
    categories: function () {
      const p = P();
      return '<section class="card sec" id="pc-categories"><div class="sec__h"><h2>Kinds of messages</h2></div><p class="small muted" style="margin-bottom:8px">Open: welcome. Ask first: your assistant needs more detail before Focused. Closed: they go to Other, and if you let it, your assistant says no for you, politely. VIPs always get through.</p>' +
        Object.keys(A.CATS).map(function (k) {
          const c = A.CATS[k], cur = p.categories[k] || 'ask';
          return row(esc(c.label), esc(c.desc), '<div class="seg" role="radiogroup" aria-label="' + esc(c.label) + '">' + [['open', 'Open'], ['ask', 'Ask first'], ['closed', 'Closed']].map(function (v) { return '<button class="seg--' + v[0] + (cur === v[0] ? ' is-on' : '') + '" role="radio" aria-checked="' + (cur === v[0]) + '" data-act="cat-set" data-k="' + k + '" data-v="' + v[0] + '">' + v[1] + '</button>'; }).join('') + '</div>');
        }).join('') + '</section>';
    },
    thresholds: function () {
      const p = P(), w = p.weights;
      return '<section class="card sec" id="pc-thresholds"><div class="sec__h"><h2>How strict your assistant is</h2></div>' +
        '<p class="small muted" style="margin-bottom:12px">Your assistant rates each message from 0 to 100: how well it fits you, how complete it is, who sent it and how urgent it is. Higher numbers mean fewer messages in Focused.</p>' +
        '<div class="stack-16"><div class="field"><label class="label" for="th-high">Important, with a notification, at <b id="th-high-v" class="lc-high">' + p.thresholds.high + '</b> or above</label><input type="range" id="th-high" min="50" max="95" value="' + p.thresholds.high + '" data-in="th"></div>' +
        '<div class="field"><label class="label" for="th-med">Focused at <b id="th-med-v" class="lc-medium">' + p.thresholds.medium + '</b> or above</label><input type="range" id="th-med" min="10" max="80" value="' + p.thresholds.medium + '" data-in="th"></div></div>' +
        '<div style="margin-top:8px">' + row('Only verified people can be marked important', 'Messages from people who haven’t confirmed who they are can still land in Focused.', sw('sw-ver', 'requireVerified', p.requireVerified)) + '</div></section>';
    },
    evidence: function () {
      const p = P();
      return '<section class="card sec" id="pc-evidence"><div class="sec__h"><h2>What your assistant asks for</h2></div><p class="small muted" style="margin-bottom:8px">When it may ask questions, your assistant asks for what’s missing, in the conversation and marked as your assistant.</p>' +
        Object.keys(EV_OPTS).map(function (k) {
          const have = p.evidence[k] || [];
          return '<div class="setrow"><div class="setrow__t"><b>' + esc(A.CATS[k].label) + '</b><span>' + (have.length ? have.length + ' required' : 'Nothing required') + '</span></div><div class="row wrap" style="gap:12px;justify-content:flex-end">' +
            EV_OPTS[k].map(function (t) { const id = 'ev-' + k + '-' + t; return '<label class="check small" for="' + id + '"><input type="checkbox" id="' + id + '" data-ch="ev-t" data-k="' + k + '" data-v="' + t + '"' + (have.indexOf(t) >= 0 ? ' checked' : '') + '>' + esc(A.EVID[t].label) + '</label>'; }).join('') + '</div></div>';
        }).join('') + '</section>';
    },
    vip: function () {
      const p = P();
      const sug = (A.live ? A.pymk : VIP_SUGGEST).filter(function (id) { return p.vip.indexOf(id) < 0; });
      return '<section class="card sec" id="pc-vip"><div class="sec__h"><h2>VIPs and blocked topics</h2></div><div class="stack-16">' +
        '<div class="field"><span class="label">VIPs · always in Focused, whatever they write</span><div class="stack">' + (p.vip.length ? p.vip.map(function (id) { const u = A.P(id); return '<div class="row">' + A.avatar(u, 40) + '<div class="grow"><a class="b" href="#in.' + id + '" style="color:var(--fg)">' + esc(u.name) + '</a><div class="small muted clamp1">' + esc(u.headline) + '</div></div><button class="btn btn--tertiary btn--sm" data-act="vip-rm" data-id="' + id + '">Remove</button></div>'; }).join('') : '<span class="small muted">No VIPs yet.</span>') + '</div>' +
        (sug.length ? '<div class="row wrap" style="gap:6px;margin-top:8px"><span class="small muted">Suggested:</span>' + sug.map(function (id) { return '<button class="pill" data-act="vip-add2" data-id="' + id + '">' + I('plus', 'ico-16') + esc(A.P(id).name) + '</button>'; }).join('') + '</div>' : '') + '</div>' +
        '<div class="field"><span class="label">Blocked topics · go to Other</span><div class="pills">' + p.blocked.map(function (b) { return '<span class="tag tag--x">' + esc(b) + '<button data-act="block-rm" data-v="' + esc(b) + '" aria-label="Remove ' + esc(b) + '">' + I('x', 'ico-16') + '</button></span>'; }).join('') + '</div>' +
        '<form class="row" data-sub="block-add" style="margin-top:8px"><label class="sr" for="block-new">New blocked topic</label><input class="input" id="block-new" placeholder="Add a word or phrase" style="max-width:280px" autocomplete="off"><button class="btn btn--secondary btn--sm" type="submit">Add</button></form></div>' +
        '</div></section>';
    },
    availability: function () {
      const p = P(), h = p.hours;
      return '<section class="card sec" id="pc-availability"><div class="sec__h"><h2>Availability</h2></div>' +
        '<div class="grid3"><div class="field"><label class="label" for="h-days">Days</label><select class="select" id="h-days" data-ch="hours">' + ['Mon–Fri', 'Mon–Thu', 'Every day'].map(function (d) { return '<option' + (d === h.days ? ' selected' : '') + '>' + d + '</option>'; }).join('') + '</select></div>' +
        '<div class="field"><label class="label" for="h-start">From</label><input class="input" type="time" id="h-start" value="' + h.start + '" data-ch="hours"></div><div class="field"><label class="label" for="h-end">To (' + h.tz + ')</label><input class="input" type="time" id="h-end" value="' + h.end + '" data-ch="hours"></div></div>' +
        '<div style="margin-top:8px">' + row('Focus mode', 'Only VIPs notify you. Everything else waits for the daily summary.', sw('sw-focus', 'focus', p.focus)) + '</div></section>';
    },
    autonomy: function () {
      const a = P().autonomy;
      return '<section class="card sec" id="pc-autonomy"><div class="sec__h"><h2>What your AI assistant may do</h2><span class="small muted">By default it only sorts</span></div>' +
        row('Politely say no to messages that don’t fit', 'It answers in the conversation, marked as your assistant. When this is off, it only puts them in Other for you to decide. This includes kinds you closed and topics you blocked.', sw('sw-ad', 'autonomy.autoDecline', a.autoDecline)) +
        row('Ask the sender for what’s missing', 'For example the price or a deadline. It asks in the conversation, marked as your assistant, and the answer arrives to you too.', sw('sw-aq', 'autonomy.autoQuestion', a.autoQuestion)) +
        row('Send me a daily summary of new messages', 'Sent at <input class="input" type="time" id="dg-time" value="' + a.digestTime + '" data-ch="digest-time" style="width:auto;min-height:28px;padding:2px 8px;display:inline-block"> in your time zone.', sw('sw-dg', 'autonomy.digest', a.digest)) +
        row('Tell me right away about important messages', 'A notification with a short summary.', sw('sw-es', 'autonomy.escalate', a.escalate)) +
        row('Ask me before proposing meeting times', 'Your assistant suggests times only after you approve.', sw('sw-ap', 'autonomy.approveScheduling', a.approveScheduling)) +
        row(I('lock', 'ico-16') + ' Never make commitments for me', 'Term sheets, prices, hires and legal answers always need you. This one can’t be turned off.', sw('sw-nc', 'autonomy.neverCommit', true, true)) +
        '</section>';
    },
    privacy: function () {
      const pr = P().privacy;
      const dis = [['thesis', 'My industries'], ['response', 'My typical response times'], ['calendar', 'My calendar availability']];
      return '<section class="card sec" id="pc-privacy"><div class="sec__h"><h2>Privacy and data</h2></div>' +
        row('Keep your assistant’s notes on unanswered messages for', 'Conversations themselves stay until you or the other person delete them.', '<select class="select" style="width:auto" id="ret" data-ch="ret" aria-label="Retention">' + [['7', '7 days'], ['30', '30 days'], ['90', '90 days']].map(function (o) { return '<option value="' + o[0] + '"' + (o[0] === pr.retention ? ' selected' : '') + '>' + o[1] + '</option>'; }).join('') + '</select>') +
        row('Allow model training on my data', 'Off by default. Shared models never learn from your data without opt-in.', sw('sw-tr', 'privacy.training', pr.training)) +
        '<div class="field" style="margin-top:12px"><span class="label">Your assistant may tell people who write to you</span><div class="stack-4" style="margin-top:4px">' + dis.map(function (d) { const id = 'dis-' + d[0]; return '<label class="check" for="' + id + '"><input type="checkbox" id="' + id + '" data-ch="disclose" data-k="' + d[0] + '"' + (pr.disclose[d[0]] ? ' checked' : '') + '>' + d[1] + '</label>'; }).join('') + '</div></div></section>';
    },
  };

  function preview() {
    const now = A.intents.map(function (it) { return E.evaluate(E.prepared(it), P()); });
    const base = A.intents.map(function (it) { return E.evaluate(E.prepared(it), A.defaultPolicy); });
    const n = now.length, c = { Focused: 0, Other: 0, Spam: 0 }, moved = [];
    now.forEach(function (r, i) {
      c[FOLDER[r.lane]]++;
      if (FOLDER[r.lane] !== FOLDER[base[i].lane]) moved.push([r.p.name, FOLDER[base[i].lane], FOLDER[r.lane]]);
    });
    const colors = { Focused: 'var(--high)', Other: 'var(--low)', Spam: 'var(--bad)' };
    return '<div class="card pad stack-12" id="pol-preview"><h2 class="card__h">Live preview</h2>' +
      '<p class="small muted">How ' + (A.live ? 'these ' + n + ' sample messages' : 'today’s ' + n + ' messages') + ' would be sorted with these settings.</p>' +
      '<div class="split" role="img" aria-label="' + Object.keys(c).map(function (k) { return c[k] + ' ' + k; }).join(', ') + '">' + Object.keys(c).filter(function (k) { return c[k]; }).map(function (k) { return '<span style="width:' + (c[k] / n * 100) + '%;background:' + colors[k] + '">' + c[k] + '</span>'; }).join('') + '</div>' +
      '<ul class="stack-4">' + Object.keys(c).map(function (k) { return '<li class="row between"><span class="small">' + k + '</span><span class="small b num">' + c[k] + '</span></li>'; }).join('') + '</ul>' +
      '<div class="small">' + (moved.length ? '<b>Moved compared with the defaults</b><ul class="stack-4" style="margin-top:4px">' + moved.slice(0, 5).map(function (m) { return '<li>' + esc(m[0]) + ': ' + m[1] + ' → <b>' + m[2] + '</b></li>'; }).join('') + (moved.length > 5 ? '<li class="muted">and ' + (moved.length - 5) + ' more</li>' : '') + '</ul>' : '<span class="muted">Sorted the same way as with the defaults.</span>') + '</div>' +
      '<a class="btn btn--secondary btn--sm" href="#' + (A.live ? 'messages' : 'inbox') + '" style="align-self:flex-start">Open Messaging</a></div>';
  }
  function updatePreview() {
    const el = document.getElementById('pol-preview');
    if (el) el.outerHTML = preview();
    const v = document.getElementById('pol-ver');
    if (v) v.textContent = 'v' + P().version;
  }
  function changed(redrawSec) {
    A.policyTouched();
    if (redrawSec) { const el = document.getElementById('pc-' + redrawSec); if (el) el.outerHTML = CARDS[redrawSec](); }
    updatePreview();
    const s = document.getElementById('pol-saved');
    if (s) s.textContent = 'All changes saved';
  }

  A.view('policy', {
    render: function () {
      const p = P();
      return '<div class="page"><div class="scaffold">' +
        '<aside class="rail hide-md"><nav class="card setnav sticky" style="padding-block:8px" aria-label="Assistant settings">' + SECS.map(function (s) { return '<a href="#policy.' + s[0] + '">' + I(s[1]) + s[2] + '</a>'; }).join('') + '</nav></aside>' +
        '<div class="main">' +
          '<div class="card pad-24 stack-12"><div class="row between wrap"><h1 class="t24">Your AI assistant</h1></div>' +
            '<p class="muted t16">Anyone can message you, and every message arrives. When someone you don’t know writes, your AI assistant reads it and puts it in Focused, Other or Spam, with a short note why. Nothing is deleted, and you can move any conversation. It writes to people only if you let it, and then it says it’s your assistant.</p>' +
            '<div class="row wrap"><span class="live" id="pol-saved">All changes saved</span><a class="btn btn--secondary btn--sm" href="#a.' + A.me + '">' + I('eye', 'ico-16') + 'See your public contact page</a><button class="btn btn--tertiary btn--sm" data-act="pol-reset">Reset to defaults</button></div></div>' +
          SECS.map(function (s) { return CARDS[s[0]](); }).join('') +
        '</div>' +
        '<aside class="rail rail--right"><div class="sticky stack">' + preview() +
          '<div class="card pad stack-12"><h2 class="card__h">Try a message</h2><label class="sr" for="pt-text">Message</label><textarea class="textarea" id="pt-text" rows="4" placeholder="Paste a message someone might send you">' + esc(A.SAMPLES[0].text) + '</textarea><button class="btn btn--secondary btn--sm" data-act="pt-run" style="align-self:flex-start">' + I('spark', 'ico-16') + 'Where would it land?</button><div id="pt-out"></div></div>' +
        '</div></aside></div></div>';
    },
    mount: function (arg) {
      if (!arg) return;
      const el = document.getElementById('pc-' + arg);
      if (el) { const y = el.getBoundingClientRect().top + window.scrollY - 76; window.scrollTo(0, y); }
    },
  });

  A.act['pol-tpl'] = function (el) {
    A.applyTemplate(el.dataset.k);
    A.refresh();
    A.toast('Now starting from <b>' + esc(A.templates[el.dataset.k].name) + '</b>. Industries, VIPs and blocked topics were kept.');
  };
  A.act['pol-reset'] = function () {
    const v = P().version;
    if (A.live) {
      // Back to the rules of your own template; your industries, VIPs and blocklist stay.
      const key = A.templates[P().template] ? P().template : 'founder';
      A.applyTemplate(key);
      A.policyTouched(); A.refresh();
      A.toast('Settings reset to <b>' + esc(A.templates[key].name) + '</b>.', 'info');
      return;
    }
    A.S.policy = JSON.parse(JSON.stringify(A.defaultPolicy));
    A.S.policy.version = v;
    A.policyTouched(); A.refresh();
    A.toast('Settings reset to the demo defaults.', 'info');
  };
  A.chg['pol-sw'] = function (el) {
    set(el.dataset.k, el.checked);
    const t = el.parentNode.querySelector('.sw-t');
    if (t) t.textContent = el.checked ? 'On' : 'Off';
    changed();
    if (el.dataset.k === 'focus') A.toast(el.checked ? 'Focus mode on. Only VIPs interrupt you until you turn it off.' : 'Focus mode off.', 'info');
  };
  A.inp['pol-inst'] = function (el) { const n = document.getElementById('pol-inst-n'); if (n) n.textContent = A.fmt(el.value.length) + ' / 1,500'; };
  A.chg['pol-inst'] = function (el) { P().instructions = el.value.trim(); changed(); };
  A.act['topic-add'] = function (el) { P().openTo.push(el.dataset.v); changed('topics'); };
  A.act['topic-rm'] = function (el) { P().openTo = P().openTo.filter(function (t) { return t !== el.dataset.v; }); changed('topics'); };
  A.act['stage-t'] = function (el) { const s = P().stages, v = el.dataset.v, i = s.indexOf(v); if (i >= 0) s.splice(i, 1); else s.push(v); changed('stages'); };
  A.act['geo-t'] = function (el) { const s = P().geo, v = el.dataset.v, i = s.indexOf(v); if (i >= 0) s.splice(i, 1); else s.push(v); changed('stages'); };
  A.chg.chk = function () {
    const mn = Math.max(0, +document.getElementById('chk-min').value || 0) * 1000;
    let mx = Math.max(0, +document.getElementById('chk-max').value || 0) * 1000;
    if (mx < mn) { mx = mn; document.getElementById('chk-max').value = mx / 1000; }
    P().check = { min: mn, max: mx };
    changed();
  };
  A.act['cat-set'] = function (el) { P().categories[el.dataset.k] = el.dataset.v; changed('categories'); };
  A.inp.th = function () {
    const hi = document.getElementById('th-high'), md = document.getElementById('th-med');
    let h = +hi.value, m = +md.value;
    if (m > h - 5) { m = h - 5; md.value = m; }
    P().thresholds = { high: h, medium: m };
    document.getElementById('th-high-v').textContent = h;
    document.getElementById('th-med-v').textContent = m;
    changed();
  };
  A.chg['ev-t'] = function (el) {
    const k = el.dataset.k, v = el.dataset.v, arr = P().evidence[k] = P().evidence[k] || [];
    const i = arr.indexOf(v);
    if (el.checked && i < 0) arr.push(v);
    if (!el.checked && i >= 0) arr.splice(i, 1);
    changed();
    const sub = el.closest('.setrow').querySelector('.setrow__t span');
    if (sub) sub.textContent = arr.length ? arr.length + ' required' : 'Nothing required';
  };
  A.act['vip-rm'] = function (el) { P().vip = P().vip.filter(function (x) { return x !== el.dataset.id; }); changed('vip'); A.toast(esc(A.P(el.dataset.id).name) + ' is no longer a VIP.', 'info'); };
  A.act['vip-add2'] = function (el) { if (P().vip.indexOf(el.dataset.id) < 0) P().vip.push(el.dataset.id); changed('vip'); A.toast(esc(A.P(el.dataset.id).name) + ' is now a VIP.'); };
  A.act['block-rm'] = function (el) { P().blocked = P().blocked.filter(function (x) { return x !== el.dataset.v; }); changed('vip'); };
  A.sub['block-add'] = function (f) {
    const v = f.querySelector('input').value.trim();
    if (!v) return;
    if (P().blocked.indexOf(v) < 0) P().blocked.push(v);
    changed('vip');
    const inp = document.getElementById('block-new');
    if (inp) inp.focus();
  };
  A.chg.hours = function () { const h = P().hours; h.days = document.getElementById('h-days').value; h.start = document.getElementById('h-start').value || h.start; h.end = document.getElementById('h-end').value || h.end; changed(); };
  A.chg['digest-time'] = function (el) { P().autonomy.digestTime = el.value || '08:30'; changed(); };
  A.chg.ret = function (el) { P().privacy.retention = el.value; changed(); };
  A.chg.disclose = function (el) { P().privacy.disclose[el.dataset.k] = el.checked; changed(); };
  A.act['pt-run'] = function () {
    const t = document.getElementById('pt-text').value;
    const parsed = E.parseText(t, { verified: true });
    const r = E.evaluate(parsed.intent, P(), parsed.sender);
    document.getElementById('pt-out').innerHTML = !t.trim() ? '<p class="small muted">Paste a message first.</p>'
      : '<div class="stack-4"><b>' + FOLDER[r.lane] + '</b><span class="small">' + esc(r.why) + '</span>' + (r.missing && r.missing.length ? '<span class="small muted">Your assistant would ask for: ' + esc(r.missing.map(function (m) { return A.EVID[m] ? A.Engine.lc(A.EVID[m].label) : m; }).join(', ')) + '</span>' : '') + '</div>';
  };
})(window.ABN);
