/* Invite your LinkedIn connections: import the LinkedIn data export and send each person a personal link
   from your own email or LinkedIn. The site never writes to them.
   Live: contacts are stored on the server, private to you. Demo: parsed in the browser, kept in memory only. */
(function (A) {
  const esc = A.esc, I = A.icon;
  let data = null;          // { contacts, summary }
  let filter = 'all', query = '', shown = 100, loading = false;
  // ---------- CSV (same rules as the server) ----------
  function csvRows(text) {
    const rows = []; let row = [], f = '', q = false;
    for (let i = 0; i < text.length; i++) {
      const ch = text[i];
      if (q) { if (ch === '"') { if (text[i + 1] === '"') { f += '"'; i++; } else q = false; } else f += ch; continue; }
      if (ch === '"' && f === '') q = true;
      else if (ch === ',') { row.push(f); f = ''; }
      else if (ch === '\n') { row.push(f); f = ''; rows.push(row); row = []; }
      else if (ch !== '\r') f += ch;
    }
    if (f || row.length) { row.push(f); rows.push(row); }
    return rows;
  }
  function parseLinkedIn(text) {
    const rows = csvRows(text.replace(/^﻿/, ''));
    const h = rows.findIndex(function (r) { const l = r.map(function (c) { return c.trim().toLowerCase(); }); return l.indexOf('first name') >= 0 && l.indexOf('last name') >= 0; });
    if (h < 0) throw new Error('This doesn’t look like LinkedIn’s Connections.csv (no “First Name, Last Name” header).');
    const head = rows[h].map(function (c) { return c.trim().toLowerCase(); });
    const col = function (n) { return head.indexOf(n); };
    const get = function (r, i) { return i >= 0 && r[i] && r[i].trim() ? r[i].trim() : null; };
    const out = [];
    rows.slice(h + 1).forEach(function (r, n) {
      const first = get(r, col('first name')) || '', last = get(r, col('last name')) || '';
      if (!first && !last) return;
      const email = get(r, col('email address'));
      out.push({ id: n + 1, first: first, last: last, email: email && /^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email) ? email.toLowerCase() : null, company: get(r, col('company')), position: get(r, col('position')), url: get(r, col('url')), connectedOn: get(r, col('connected on')), status: 'new' });
    });
    if (!out.length) throw new Error('No connections found in that file.');
    return out;
  }
  function demoSummary(list) {
    return {
      total: list.length, withEmail: list.filter(function (c) { return c.email; }).length,
      invited: list.filter(function (c) { return c.status === 'invited'; }).length, joined: 0, onNetwork: 0, optedOut: 0,
    };
  }

  // ---------- data ----------
  async function load() {
    if (!A.live) { if (!data) data = { contacts: [], summary: demoSummary([]), demo: true }; return; }
    loading = true;
    try { data = await A.Live.call('GET', 'api/contacts'); }
    catch (e) { A.toast(esc(e.message), 'warn'); }
    loading = false;
  }
  function paint() { const el = document.getElementById('ct-body'); if (el) el.innerHTML = body(); }

  async function upload(file) {
    if (!file) return;
    const isZip = /\.zip$/i.test(file.name);
    if (!isZip && !/\.csv$/i.test(file.name)) { A.toast('Choose the LinkedIn export (.zip) or Connections.csv.', 'warn'); return; }
    if (file.size > 25 * 1024 * 1024) { A.toast('That file is larger than 25 MB.', 'warn'); return; }
    const zone = document.getElementById('ct-drop');
    if (zone) zone.classList.add('is-busy');
    try {
      if (A.live) {
        const res = await fetch('api/contacts/import', { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/octet-stream' }, body: file });
        const r = await res.json().catch(function () { return {}; });
        if (!res.ok) throw new Error(r.error || 'The import failed (' + res.status + ').');
        await load();
        A.toast('Imported ' + r.rows.toLocaleString() + ' connections' + (r.added && r.updated ? ' (' + r.added + ' new)' : '') + '. ' + r.withEmail.toLocaleString() + ' have an email address' + (r.onNetwork ? ', ' + r.onNetwork + ' already on the network' : '') + '.', 'info');
      } else {
        if (isZip) throw new Error('In the demo, unzip the export and choose Connections.csv. The live server takes the .zip directly.');
        const list = parseLinkedIn(await file.text());
        data = { contacts: list, summary: demoSummary(list), demo: true };
        A.toast('Read ' + list.length.toLocaleString() + ' connections in your browser. Nothing was uploaded.', 'info');
      }
      filter = 'all'; shown = 100;
      paint();
    } catch (e) { A.toast(esc(e.message), 'warn'); }
    finally { if (zone) zone.classList.remove('is-busy'); }
  }

  // ---------- rendering ----------
  const STATUS = {
    new: ['Not invited', ''], invited: ['Link shared', 'accent'], joined: ['Joined', 'high'], member: ['Already here', 'high'], opted_out: ['No invitations', 'muted'],
  };
  const FILTERS = [['all', 'All'], ['email', 'With email'], ['noemail', 'No email'], ['invited', 'Link shared'], ['here', 'Joined or here']];
  function matches(c) {
    if (filter === 'email' && !(c.email && c.status === 'new')) return false;
    if (filter === 'noemail' && (c.email || c.status === 'joined' || c.status === 'member')) return false;
    if (filter === 'invited' && c.status !== 'invited') return false;
    if (filter === 'here' && c.status !== 'joined' && c.status !== 'member') return false;
    if (query) {
      const hay = (c.first + ' ' + c.last + ' ' + (c.company || '') + ' ' + (c.position || '') + ' ' + (c.email || '')).toLowerCase();
      if (hay.indexOf(query) < 0) return false;
    }
    return true;
  }

  function howTo() {
    return '<section class="card pad stack-16">' +
      '<div><h2 class="card__h">1. Download your connections from LinkedIn</h2><ol class="ct-steps small">' +
        '<li>On LinkedIn open <b>Me → Settings &amp; Privacy → Data privacy → Get a copy of your data</b>.</li>' +
        '<li>Choose <b>Want something in particular?</b>, tick <b>Connections</b>, and select <b>Request archive</b>.</li>' +
        '<li>LinkedIn emails you a download link, usually within 10 minutes.</li></ol></div>' +
      '<div class="stack"><h2 class="card__h">2. Upload it here</h2>' +
        '<label class="ct-drop" id="ct-drop" for="ct-file">' + I('archive', 'ico-20') + '<span><b>Choose the .zip or Connections.csv</b><span class="small muted">' + (A.live ? 'or drop it here' : 'or drop Connections.csv here · read in your browser, nothing is uploaded') + '</span></span></label>' +
        '<input type="file" id="ct-file" accept=".zip,.csv,text/csv,application/zip" class="sr"></div>' +
      '<div class="note">' + I('lock') + '<div class="small">LinkedIn includes an email address only for connections who allow it, often a minority. You get a personal link for everyone, ready to send from your own email or as a LinkedIn message. Knockero never writes to your contacts. They are private to you, and you can delete them at any time.</div></div>' +
      '</section>';
  }

  function stats(s) {
    const cell = function (n, l) { return '<div class="ct-stat"><b>' + n.toLocaleString() + '</b><span>' + l + '</span></div>'; };
    return '<div class="ct-stats">' + cell(s.total, 'imported') + cell(s.withEmail, 'with email') + cell(s.invited, 'link shared') + cell(s.joined, 'joined') + cell(s.onNetwork, 'already here') + '</div>';
  }

  function row(c) {
    const st = STATUS[c.status] || STATUS.new;
    const sub = [c.position, c.company].filter(Boolean).join(' · ');
    let acts = '';
    if (c.status === 'joined' || c.status === 'member') acts = c.memberId ? '<a class="btn btn--tertiary btn--sm" href="#in.' + esc(c.memberId) + '">View profile</a>' : '';
    else if (c.status === 'opted_out') acts = '';
    else {
      acts = '<button class="btn ' + (c.status === 'new' ? 'btn--secondary' : 'btn--tertiary') + ' btn--sm" data-act="ct-link" data-id="' + c.id + '">' + I(c.email ? 'mail' : 'copy', 'ico-16') + 'Invite</button>' +
        (c.url ? '<a class="btn btn--tertiary btn--sm" href="' + esc(c.url) + '" target="_blank" rel="noopener noreferrer">' + I('ext', 'ico-16') + 'LinkedIn</a>' : '');
    }
    return '<div class="ct-row">' +
      A.avatar({ name: (c.first + ' ' + c.last).trim() || '?' }, 40) +
      '<div class="grow stack-4" style="min-width:0"><div class="row wrap" style="gap:8px"><b class="clamp1">' + esc(c.first + ' ' + c.last) + '</b><span class="ct-st ct-st--' + st[1] + '">' + st[0] + (c.status === 'invited' && c.invitedAt ? ' · ' + new Date(c.invitedAt).toLocaleDateString() : '') + '</span></div>' +
        (sub ? '<div class="small muted clamp1">' + esc(sub) + '</div>' : '') +
        '<div class="small ' + (c.email ? '' : 'muted') + ' clamp1">' + (c.email ? esc(c.email) : 'No email in the export') + '</div></div>' +
      '<div class="ct-acts">' + acts + '</div></div>';
  }

  function body() {
    if (loading && !data) return '<section class="card pad"><p class="muted">Loading your contacts…</p></section>';
    if (!data || !data.contacts.length) return howTo();
    const s = data.summary, list = data.contacts.filter(matches);
    const note = data.demo ? '<div class="note">' + I('info') + '<div class="small">Demo: your file stays in this browser tab.</div></div>'
      : '<div class="note">' + I('info') + '<div class="small">You send each invitation yourself, so it comes from you and not from us. Write only to people who know you: some countries, such as Germany and Serbia, require consent before advertising by email.</div></div>';
    return '<section class="card pad stack-16">' + stats(s) + note +
        '<div class="row wrap" style="gap:8px">' +
          '<label class="btn btn--tertiary" for="ct-file">' + I('repost', 'ico-20') + 'Import a newer export</label><input type="file" id="ct-file" accept=".zip,.csv,text/csv,application/zip" class="sr">' +
          '<button class="btn btn--tertiary" data-act="ct-delete" style="margin-left:auto">' + I('x', 'ico-20') + 'Delete imported contacts</button>' +
        '</div></section>' +
      '<section class="card">' +
        '<div class="pad stack-12" style="padding-bottom:12px"><div class="pills" role="tablist" aria-label="Filter contacts">' + FILTERS.map(function (f) { return '<button class="pill' + (filter === f[0] ? ' is-on' : '') + '" role="tab" aria-selected="' + (filter === f[0]) + '" data-act="ct-filter" data-k="' + f[0] + '">' + f[1] + '</button>'; }).join('') + '</div>' +
        '<label class="sr" for="ct-q">Search contacts</label><input class="input" id="ct-q" type="search" placeholder="Search by name, company or email" value="' + esc(query) + '" data-in="ct-q"></div>' +
        '<div id="ct-list">' + list.slice(0, shown).map(row).join('') + (list.length ? '' : '<p class="pad muted">No contacts match.</p>') + '</div>' +
        (list.length > shown ? '<div class="pad"><button class="btn btn--tertiary btn--block" data-act="ct-more">Show more (' + (list.length - shown).toLocaleString() + ')</button></div>' : '') +
      '</section>';
  }

  // ---------- global search: "Your LinkedIn contacts" ----------
  let gsT = null, gsSeq = 0;
  function gsItem(c) {
    const name = (c.first + ' ' + c.last).trim() || 'LinkedIn member';
    const sub = [c.position, c.company].filter(Boolean).join(' · ');
    const here = c.status === 'joined' || c.status === 'member';
    const tag = here ? 'On Knockero' : c.status === 'invited' ? 'Link shared' : c.status === 'opted_out' ? 'No invitations' : c.hasEmail ? 'Has email' : '';
    const body = A.avatar({ name: name }, 32) + '<span class="grow"><span class="b clamp1" style="display:block">' + esc(name) + (tag ? ' <span class="ct-st' + (here ? ' ct-st--high' : '') + '">' + tag + '</span>' : '') + '</span>' +
      (sub ? '<span class="small muted clamp1" style="display:block">' + esc(sub) + '</span>' : '') + '</span>';
    if (here && c.memberId) return '<a class="gsearch__item" href="#in.' + esc(c.memberId) + '">' + body + '</a>';
    return '<div class="gsearch__item gs-ct"><button class="gs-ct__open" data-act="gs-ct-open" data-q="' + esc(name) + '" title="Open in your contacts">' + body + '</button>' +
      '<span class="gs-ct__acts">' + (c.status === 'opted_out' ? '' : '<button class="iconbtn" data-act="gs-ct-copy" data-id="' + c.id + '" data-name="' + esc(c.first) + '" title="Copy invite message" aria-label="Copy invite message for ' + esc(name) + '">' + I('copy', 'ico-16') + '</button>') +
      (c.url ? '<a class="iconbtn" href="' + esc(c.url) + '" target="_blank" rel="noopener noreferrer" title="Open on LinkedIn" aria-label="Open ' + esc(name) + ' on LinkedIn">' + I('ext', 'ico-16') + '</a>' : '') + '</span></div>';
  }
  A.ui.contactSearch = function (q, raw, noLocal) {
    clearTimeout(gsT);
    const seq = ++gsSeq;
    gsT = setTimeout(function () {
      A.Live.call('GET', 'api/contacts/search?q=' + encodeURIComponent(q)).then(function (list) {
        const slot = document.getElementById('gs-ct');
        if (seq !== gsSeq || !slot) return;
        slot.innerHTML = list.length
          ? '<div class="gsearch__h">Your LinkedIn contacts · only you see these</div>' + list.map(gsItem).join('')
          : (noLocal ? '<div class="gsearch__h">No results for “' + esc(raw) + '”</div>' : '');
      }, function () { const slot = document.getElementById('gs-ct'); if (slot && seq === gsSeq) slot.innerHTML = ''; });
    }, 200);
  };
  A.act['gs-ct-open'] = function (el) { A._ctQuery = el.dataset.q; if (A.route && A.route.name === 'contacts') A.render(); else A.go('contacts'); };
  A.act['gs-ct-copy'] = async function (el) {
    try {
      const r = await A.Live.call('POST', 'api/contacts/' + el.dataset.id + '/link');
      if (!r.url) { A.toast(esc(el.dataset.name) + (r.status === 'opted_out' ? ' asked not to get invitations.' : ' is already on Knockero.'), 'info'); return; }
      A.copy(r.message, 'Invite message with ' + esc(el.dataset.name) + '’s personal link copied. Paste it into a LinkedIn message.');
      await A.Live.call('POST', 'api/contacts/' + el.dataset.id + '/shared');
    } catch (e) { A.toast(esc(e.message), 'warn'); }
  };

  A.view('contacts', {
    nav: 'network',
    render: function () {
      if (A._ctQuery) { query = A._ctQuery.toLowerCase(); filter = 'all'; shown = 100; A._ctQuery = null; }
      return '<div class="page"><div class="stack-16" style="max-width:860px;margin-inline:auto">' +
        '<div class="stack-4"><h1 class="ct-h1">Invite your LinkedIn connections</h1><p class="muted">Bring the people you already work with. Each one gets a personal link that you send yourself, from your own email or LinkedIn.</p></div>' +
        '<div class="stack-16" id="ct-body">' + body() + '</div></div></div>';
    },
    mount: function () {
      const root = document.getElementById('ct-body');
      root.addEventListener('change', function (e) { if (e.target.id === 'ct-file') upload(e.target.files[0]); });
      root.addEventListener('dragover', function (e) { if (e.target.closest('#ct-drop')) { e.preventDefault(); e.target.closest('#ct-drop').classList.add('is-over'); } });
      root.addEventListener('dragleave', function (e) { const z = e.target.closest('#ct-drop'); if (z) z.classList.remove('is-over'); });
      root.addEventListener('drop', function (e) { const z = e.target.closest('#ct-drop'); if (!z) return; e.preventDefault(); z.classList.remove('is-over'); upload(e.dataTransfer.files[0]); });
      if (A.live || !data) load().then(paint);
    },
  });

  A.act['ct-filter'] = function (el) { filter = el.dataset.k; shown = 100; paint(); };
  A.act['ct-more'] = function () { shown += 200; paint(); };
  let qT;
  A.inp['ct-q'] = function (el) {
    clearTimeout(qT);
    qT = setTimeout(function () {
      query = el.value.trim().toLowerCase();
      const list = document.getElementById('ct-list');
      if (list) list.innerHTML = data.contacts.filter(matches).slice(0, shown).map(row).join('') || '<p class="pad muted">No contacts match.</p>';
    }, 150);
  };
  // One person at a time: the text can be changed, and it leaves from the member's own mailbox or LinkedIn.
  let inv = null;           // { c, url }
  function inviteHrefs() {
    const v = function (id) { return encodeURIComponent(document.getElementById(id).value); }, to = encodeURIComponent(inv.c.email);
    return { mail: 'mailto:' + to + '?subject=' + v('inv-subject') + '&body=' + v('inv-text').replace(/%0A/g, '%0D%0A'), gmail: 'https://mail.google.com/mail/?view=cm&fs=1&to=' + to + '&su=' + v('inv-subject') + '&body=' + v('inv-text') };
  }
  A.act['ct-link'] = async function (el) {
    const c = data.contacts.find(function (x) { return String(x.id) === el.dataset.id; });
    let r;
    if (!A.live) {
      const url = location.origin + location.pathname + '#welcome';
      r = { url: url, subject: 'Connecting on ' + A.brand.name, message: 'Hi ' + c.first + ',\n\nI’ve moved my inbound business requests to ' + A.brand.name + ': an AI agent I control screens them. Setting up your own agent takes two minutes:\n\n' + url };
    } else {
      try { r = await A.Live.call('POST', 'api/contacts/' + c.id + '/link'); }
      catch (e) { A.toast(esc(e.message), 'warn'); return; }
      if (!r.url) { c.status = r.status; paint(); A.toast(esc(c.first) + (r.status === 'opted_out' ? ' asked not to get invitations.' : ' is already on the network.'), 'info'); return; }
    }
    inv = { c: c, url: r.url };
    A.modal({
      title: 'Invite ' + esc(c.first + ' ' + c.last),
      body: '<div class="stack-16">' +
        (c.email ? '<div class="small"><span class="muted">To:</span> ' + esc(c.email) + '</div><div class="field"><label class="label" for="inv-subject">Subject</label><input class="input" id="inv-subject" maxlength="150" value="' + esc(r.subject) + '"></div>' : '') +
        '<div class="field"><label class="label" for="inv-text">Your message</label><textarea class="textarea" id="inv-text" rows="9" maxlength="1800">' + esc(r.message) + '</textarea><span class="hint">Make it yours. Keep the link: it is personal and connects the two of you.</span></div></div>',
      foot: '<button class="btn btn--tertiary" data-act="inv-copy">' + I('copy', 'ico-20') + 'Copy text</button>' + (c.email
        ? '<button class="btn btn--secondary" data-act="inv-open" data-k="gmail">Open in Gmail</button><button class="btn btn--primary" data-act="inv-open" data-k="mail">' + I('mail', 'ico-20') + 'Open in my email app</button>'
        : c.url ? '<button class="btn btn--primary" data-act="inv-copy" data-k="linkedin">' + I('ext', 'ico-20') + 'Copy and open LinkedIn</button>' : ''),
    });
  };
  function shared() {
    const c = inv.c;
    c.status = 'invited'; c.invitedAt = new Date().toISOString();
    data.summary.invited = data.contacts.filter(function (x) { return x.status === 'invited'; }).length;
    A.closeModal(); paint();
    if (A.live) A.Live.call('POST', 'api/contacts/' + c.id + '/shared').catch(function () { /* only the date is missing */ });
  }
  function hasLink() {
    if (document.getElementById('inv-text').value.indexOf(inv.url) >= 0) return true;
    A.toast('The personal link is missing from your text. Put it back: <span class="kbd">' + esc(inv.url) + '</span>', 'warn');
    return false;
  }
  A.act['inv-open'] = function (el) {
    if (!hasLink()) return;
    const h = inviteHrefs();
    if (el.dataset.k === 'gmail') window.open(h.gmail, '_blank', 'noopener'); else location.href = h.mail;
    shared();
  };
  A.act['inv-copy'] = function (el) {
    if (!hasLink()) return;
    A.copy(document.getElementById('inv-text').value, 'Copied. Paste it into your message to ' + esc(inv.c.first) + '.');
    if (el.dataset.k === 'linkedin') window.open(inv.c.url, '_blank', 'noopener');
    shared();
  };

  A.act['ct-delete'] = function () {
    A.modal({
      title: 'Delete imported contacts?',
      body: '<p>This removes all ' + data.summary.total.toLocaleString() + ' imported contacts. Links you already shared stop working. People who joined stay connected with you.</p>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--danger" data-act="ct-delete-go">Delete contacts</button>',
    });
  };
  A.act['ct-delete-go'] = async function () {
    A.closeModal();
    if (A.live) { try { await A.Live.call('DELETE', 'api/contacts'); } catch (e) { A.toast(esc(e.message), 'warn'); return; } }
    data = null;
    await load(); paint();
    A.toast('Imported contacts deleted.', 'info');
  };

  // ---------- the invited person ----------

  A.view('invite', {
    lo: true,
    render: function () { return '<div class="auth"><div class="card auth__card" id="inv-card"><p class="muted">Opening your invitation…</p></div></div>'; },
    mount: async function (code) {
      const card = document.getElementById('inv-card');
      if (!A.live) { card.innerHTML = '<h1>Invitation</h1><p class="muted">Invitation links open on the live network. This is the demo site.</p><a class="btn btn--primary btn--block" href="#welcome">See how it works</a>'; return; }
      try {
        const inv = await A.Live.call('GET', 'api/invites/' + encodeURIComponent(code));
        if (A.S.signedIn) {
          card.innerHTML = '<h1>You’re already signed in</h1><p class="muted">This invitation from ' + esc(inv.inviter.name) + ' is for a new account. Sign out first to accept it, or continue as ' + esc(A.P(A.me).name) + '.</p><a class="btn btn--primary btn--block" href="#feed">Continue</a>';
          return;
        }
        A.invite = Object.assign({ code: code }, inv);
        A.go('join');
      } catch (e) {
        card.innerHTML = '<h1>Invitation</h1><p class="muted">' + esc(e.message) + '</p><a class="btn btn--primary btn--block" href="#join">Create your agent</a><a class="btn btn--tertiary btn--block" href="#signin">Sign in</a>';
      }
    },
  });

  A.view('optout', {
    lo: true,
    render: function (code) {
      return '<div class="auth"><div class="card auth__card" id="oo-card"><h1>Stop invitations</h1><p class="muted">Nobody will be able to make an invitation to ' + esc(A.brand.name) + ' for this email address again.</p>' +
        '<button class="btn btn--primary btn--block" data-act="optout" data-code="' + esc(code) + '">Stop invitations</button></div></div>';
    },
  });
  A.act.optout = async function (el) {
    const card = document.getElementById('oo-card');
    if (!A.live) { card.innerHTML = '<h1>Stop invitations</h1><p class="muted">This works on the live network.</p>'; return; }
    try {
      await A.Live.call('POST', 'api/invites/' + encodeURIComponent(el.dataset.code) + '/optout');
      card.innerHTML = '<h1>Done</h1><p class="muted">You won’t receive invitations to this address again. If you change your mind, you can still join any time.</p><a class="btn btn--secondary btn--block" href="#welcome">What is ' + esc(A.brand.name) + '?</a>';
    } catch (e) { card.innerHTML = '<h1>Stop invitations</h1><p class="muted">That link isn’t valid any more, so no further invitations will use it.</p>'; }
  };
})(window.ABN);
