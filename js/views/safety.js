/* Blocking and reporting (every member), and the moderators' page #moderation (members listed in ADMIN_EMAILS). Live mode only. */
(function (A) {
  const esc = A.esc, I = A.icon;
  const call = function (m, u, b) { return A.Live.call(m, u, b); };
  const REASONS = [['spam', 'Spam or unwanted advertising'], ['fake', 'Fake profile or pretending to be someone'], ['scam', 'Scam or fraud'], ['harassment', 'Harassment, hate or threats'], ['illegal', 'Illegal content'], ['other', 'Something else']];
  const LABEL = {}; REASONS.forEach(function (r) { LABEL[r[0]] = r[1]; });
  const KIND = { post: 'Post', comment: 'Comment', message: 'Message', knock: 'Knock', job: 'Job posting', member: 'Profile' };
  let menuN = 0;

  function isBlocked(id) { return ((A.social && A.social.blocked) || []).indexOf(id) >= 0; }

  /** The "…" menu. items: [[act, icon, label, data]] */
  function dots(label, items) {
    const id = 'mm' + (++menuN);
    return '<div class="menu-wrap"><button class="iconbtn" data-act="menu" data-menu="' + id + '" aria-haspopup="true" aria-expanded="false" aria-label="' + esc(label) + '" title="' + esc(label) + '">' + I('more', 'ico-20') + '</button>' +
      '<div class="menu menu--sm" id="menu-' + id + '" hidden><div class="menu__sec">' + items.map(function (x) {
        return '<button class="menu__a" data-act="' + x[0] + '"' + Object.keys(x[3]).map(function (k) { return ' data-' + k + '="' + esc(x[3][k]) + '"'; }).join('') + '>' + I(x[1]) + x[2] + '</button>';
      }).join('') + '</div></div></div>';
  }
  function blockItem(m) {
    return isBlocked(m.id) ? ['unblock', 'check', 'Unblock ' + esc(m.name), { id: m.id }] : ['block', 'block', 'Block ' + esc(m.name), { id: m.id, name: m.name }];
  }
  /** On profiles, company pages and conversations. m: { id, name, kind } */
  A.ui.memberMenu = function (m) {
    if (!A.live || !A.S.signedIn || m.id === A.me || m.id.indexOf('anon-') === 0) return '';
    return dots('More about ' + m.name, [blockItem(m), ['report', 'flag', 'Report ' + esc(m.name), { kind: 'member', id: m.id, name: m.name }]]);
  };
  A.ui.postMenu = function (p) {
    if (!A.live || !A.S.signedIn || p.mine) return '';
    return dots('More about this post', [['report', 'flag', 'Report this post', { kind: 'post', id: p.id }], blockItem(p.author)]);
  };
  A.ui.reportBtn = function (kind, id, cls) {
    return '<button class="' + (cls || 'iconbtn') + '" data-act="report" data-kind="' + kind + '" data-id="' + esc(id) + '" aria-label="Report this ' + kind + '" title="Report">' + (cls ? 'Report' : I('flag', 'ico-16')) + '</button>';
  };

  // ---------- block ----------
  A.act.block = function (el) {
    A.closeMenus();
    A.modal({
      title: 'Block ' + esc(el.dataset.name) + '?',
      body: '<p>You stop seeing each other’s posts and comments, and neither of you can send messages, Knocks or invitations. If you’re connected, the connection ends. They aren’t told.</p>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--danger" data-act="block-yes" data-id="' + esc(el.dataset.id) + '" data-name="' + esc(el.dataset.name) + '">Block</button>',
    });
  };
  async function changed() {
    await A.Live.bootstrap();
    A.Posts.reset();
    A.refresh();
    A.Messages.reopen();
  }
  A.act['block-yes'] = async function (el) {
    el.disabled = true;
    try {
      await call('POST', 'api/blocks/' + encodeURIComponent(el.dataset.id));
      A.closeModal();
      await changed();
      A.toast(esc(el.dataset.name) + ' is blocked. You can undo it under Account and email.', 'info');
    } catch (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); }
  };
  A.act.unblock = async function (el) {
    try { await call('DELETE', 'api/blocks/' + encodeURIComponent(el.dataset.id)); await changed(); A.toast('Unblocked.', 'info'); }
    catch (e) { A.toast(esc(e.message), 'warn'); }
  };
  /** Settings: who you blocked. Filled after the page renders. */
  A.ui.blockedList = function (box) {
    call('GET', 'api/blocks').then(function (list) {
      box.innerHTML = list.length ? '<div class="stack">' + list.map(function (m) {
        return '<div class="row" style="gap:10px">' + A.avatar(m, 36) + '<div class="grow"><b>' + esc(m.name) + '</b><div class="small muted clamp1">' + esc(m.headline) + '</div></div><button class="btn btn--tertiary btn--sm" data-act="unblock" data-id="' + esc(m.id) + '">Unblock</button></div>';
      }).join('') + '</div>' : '<p class="small muted">You haven’t blocked anyone. “Block” is in the … menu on a profile, a post or a conversation.</p>';
    }, function (e) { box.innerHTML = '<p class="small muted">' + esc(e.message) + '</p>'; });
  };

  // ---------- report ----------
  A.act.report = function (el) {
    A.closeMenus();
    const kind = el.dataset.kind;
    A.modal({
      title: 'Report ' + (kind === 'member' ? esc(el.dataset.name) : 'this ' + (kind === 'job' ? 'job posting' : kind)),
      body: '<form class="stack-12" id="rp-form"><fieldset class="stack" style="border:0;padding:0;margin:0"><legend class="label" style="margin-bottom:8px">What is wrong?</legend>' +
        REASONS.map(function (r, i) { return '<label class="check" for="rp-' + r[0] + '"><input type="radio" name="rp" id="rp-' + r[0] + '" value="' + r[0] + '"' + (i ? '' : ' checked') + '> ' + r[1] + '</label>'; }).join('') + '</fieldset>' +
        '<div class="field"><label class="label" for="rp-note">Anything else we should know? <span class="muted">(optional)</span></label><textarea class="textarea" id="rp-note" rows="3" maxlength="1000"></textarea></div>' +
        '<p class="small muted">A moderator looks at it. The person isn’t told who reported them.</p><p class="small err" id="rp-err" role="alert" hidden></p></form>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--primary" data-act="report-send" data-kind="' + esc(kind) + '" data-id="' + esc(el.dataset.id) + '">Send report</button>',
    });
  };
  A.act['report-send'] = async function (el) {
    const err = document.getElementById('rp-err');
    el.disabled = true;
    try {
      await call('POST', 'api/reports', { kind: el.dataset.kind, targetId: el.dataset.id, reason: document.querySelector('input[name="rp"]:checked').value, note: document.getElementById('rp-note').value });
      A.closeModal();
      A.toast('Thanks. A moderator will look at it.', 'info');
    } catch (e) { el.disabled = false; err.textContent = e.message; err.hidden = false; }
  };

  // ---------- moderators ----------
  const TABS = [['reports', 'Reports'], ['members', 'Members'], ['history', 'History']];
  let stats = null, q = '', timer = null;

  function who(m) { return m ? '<a class="b" href="' + (m.kind === 'company' ? '#company.' : '#in.') + esc(m.id) + '" style="color:var(--fg)">' + esc(m.name) + '</a>' : '<span class="muted">a deleted account</span>'; }
  function kpi(n, label, extra) { return '<div class="kpi"><b>' + A.fmt(n) + '</b><span>' + label + (extra ? ' <span class="muted">(+' + A.fmt(extra) + ' this week)</span>' : '') + '</span></div>'; }
  function statsHtml() {
    if (!stats) return '<p class="muted small">Loading…</p>';
    return '<div class="repgrid">' + kpi(stats.people, 'People', stats.newPeople) + kpi(stats.companies, 'Company pages') + kpi(stats.posts, 'Posts', stats.newPosts) + kpi(stats.knocks, 'Knocks', stats.newKnocks) + '</div>' +
      (stats.suspended || stats.failedEmails ? '<p class="small muted" style="margin-top:12px">' + (stats.suspended ? stats.suspended + ' suspended. ' : '') + (stats.failedEmails ? '<b class="lc-blocked">' + stats.failedEmails + ' emails failed to send this week.</b> Check the SMTP settings.' : '') + '</p>' : '');
  }
  function caseCard(c) {
    const open = c.status === 'open', removable = c.kind !== 'member' && c.kind !== 'knock';
    return '<section class="card pad stack-12"><div class="row between wrap"><div class="row" style="gap:8px"><span class="tag">' + (KIND[c.kind] || esc(c.kind)) + '</span><span>' + (c.kind === 'member' ? '' : 'by ') + who(c.subject) + '</span>' + (c.suspended ? '<span class="tag">Suspended</span>' : '') + '</div><span class="small muted">' + A.Posts.when(c.at) + '</span></div>' +
      '<div class="rawmsg" style="white-space:pre-line">' + esc(c.snapshot) + '</div>' +
      '<ul class="stack-4">' + c.reports.map(function (r) { return '<li class="small"><b>' + esc(LABEL[r.reason] || r.reason) + '</b> · ' + (r.by ? esc(r.by.name) : 'a deleted account') + (r.note ? ': “' + esc(r.note) + '”' : '') + '</li>'; }).join('') + '</ul>' +
      (open ? '<div class="row wrap">' + (c.kind === 'post' ? '<a class="btn btn--tertiary btn--sm" href="#post.' + esc(c.targetId) + '">Open</a>' : '') +
          '<button class="btn btn--secondary btn--sm" data-act="mod-do" data-id="' + c.id + '" data-v="dismiss">Dismiss</button>' +
          (removable ? '<button class="btn btn--danger btn--sm" data-act="mod-do" data-id="' + c.id + '" data-v="remove" data-kind="' + esc(c.kind) + '">Remove the ' + (c.kind === 'job' ? 'job posting' : esc(c.kind)) + '</button>' : '') +
          (c.subject && !c.suspended ? '<button class="btn btn--danger btn--sm" data-act="mod-do" data-id="' + c.id + '" data-v="suspend" data-name="' + esc(c.subject.name) + '">Suspend ' + esc(c.subject.name) + '</button>' : '') + '</div>'
        : '<p class="small muted">' + esc(c.status.charAt(0).toUpperCase() + c.status.slice(1)) + ' by ' + (c.handledBy ? esc(c.handledBy.name) : 'a former moderator') + ' ' + A.Posts.when(c.handledAt) + '</p>') + '</section>';
  }
  function reportsHtml(list) { return list.length ? list.map(caseCard).join('') : '<div class="card pad muted">Nothing is waiting. Reports from members show up here.</div>'; }
  function membersHtml(list) {
    return list.length ? list.map(function (m) {
      return '<div class="person-row">' + A.avatar(m, 40) + '<div class="grow">' + who(m) + (m.kind === 'company' ? ' <span class="tag">Company</span>' : '') + (m.moderator ? ' <span class="tag tag--accent">Moderator</span>' : '') +
        '<div class="small muted">' + esc([m.email ? m.email + (m.emailVerified ? '' : ' (not confirmed)') : '', 'joined ' + A.Posts.when(m.joined)].filter(Boolean).join(' · ')) + '</div>' +
        (m.suspendedAt ? '<div class="small lc-blocked">Suspended ' + A.Posts.when(m.suspendedAt) + (m.suspendedReason ? ': ' + esc(m.suspendedReason) : '') + '</div>' : '') + '</div>' +
        (m.suspendedAt ? '<button class="btn btn--secondary btn--sm" data-act="mod-restore" data-id="' + esc(m.id) + '">Restore</button>' : m.moderator ? '' : '<button class="btn btn--tertiary btn--sm" data-act="mod-suspend" data-id="' + esc(m.id) + '" data-name="' + esc(m.name) + '">Suspend</button>') + '</div>';
    }).join('') : '<p class="muted small">Nobody matches.</p>';
  }
  const DID = { dismiss: 'dismissed a report about', remove: 'removed content by', suspend: 'suspended', restore: 'restored' };
  function historyHtml(list) {
    return '<section class="card pad stack">' + (list.length ? list.map(function (h) {
      return '<div class="small" style="padding-block:6px;border-bottom:1px solid var(--line)"><b>' + esc(h.by) + '</b> ' + (DID[h.action] || esc(h.action)) + ' <b>' + esc(h.subject) + '</b>' + (h.action === 'remove' ? ' (' + (KIND[h.kind] || esc(h.kind)).toLowerCase() + ')' : '') + ' <span class="muted">' + A.Posts.when(h.at) + '</span>' + (h.note ? '<div class="muted">“' + esc(h.note) + '”</div>' : '') + '</div>';
    }).join('') : '<p class="muted small">No decisions yet.</p>') + '</section>';
  }
  function tabOf(arg) { return TABS.some(function (t) { return t[0] === arg; }) ? arg : 'reports'; }
  function fill(tab) {
    const box = document.getElementById('mod-body');
    if (!box) return;
    const fail = function (e) { box.innerHTML = '<div class="card pad muted">' + esc(e.message) + '</div>'; };
    if (tab === 'reports') call('GET', 'api/admin/reports').then(function (l) { box.innerHTML = reportsHtml(l); if (A.account) A.account.openReports = l.length; }, fail);
    else if (tab === 'history') call('GET', 'api/admin/history').then(function (l) { box.innerHTML = historyHtml(l); }, fail);
    else call('GET', 'api/admin/members?q=' + encodeURIComponent(q)).then(function (l) { const r = document.getElementById('mod-list'); if (r) r.innerHTML = membersHtml(l); }, fail);
    call('GET', 'api/admin/overview').then(function (s) { stats = s; const el = document.getElementById('mod-stats'); if (el) el.innerHTML = statsHtml(); }, function () { /* the list shows the error */ });
  }
  A.view('moderation', {
    render: function (arg) {
      if (!A.live || !A.account || !A.account.moderator) return '<div class="page"><div class="card pad-24 stack-12" style="max-width:560px;margin-inline:auto;text-align:center"><h1 class="t24">This page doesn’t exist</h1><div><a class="btn btn--primary" href="#feed">Go to your feed</a></div></div></div>';
      const tab = tabOf(arg);
      return '<div class="page"><div class="stack-16" style="max-width:860px;margin-inline:auto"><h1 class="ct-h1">Moderation</h1><section class="card pad" id="mod-stats">' + statsHtml() + '</section>' +
        '<nav class="tabs card" aria-label="Moderation">' + TABS.map(function (t) { return '<a class="tab' + (t[0] === tab ? ' is-on' : '') + '" href="#moderation' + (t[0] === 'reports' ? '' : '.' + t[0]) + '"' + (t[0] === tab ? ' aria-current="page"' : '') + '>' + t[1] + '</a>'; }).join('') + '</nav>' +
        '<div class="stack-16" id="mod-body">' + (tab === 'members' ? '<section class="card pad stack-12"><div class="ibsearch">' + I('search') + '<input id="mod-q" type="search" placeholder="Name or email" aria-label="Search members" data-in="mod-q" value="' + esc(q) + '"></div><div id="mod-list"><p class="muted small">Loading…</p></div></section>' : '<p class="muted small">Loading…</p>') + '</div></div></div>';
    },
    mount: function (arg) { if (A.live && A.account && A.account.moderator) fill(tabOf(arg)); },
  });
  A.inp['mod-q'] = function (el) { clearTimeout(timer); timer = setTimeout(function () { q = el.value.trim(); fill('members'); }, 250); };

  A.act['mod-do'] = function (el) {
    const v = el.dataset.v, id = el.dataset.id;
    if (v === 'dismiss') { decide(id, v, '', el); return; }
    A.modal({
      title: v === 'remove' ? 'Remove this?' : 'Suspend ' + esc(el.dataset.name) + '?',
      body: '<div class="stack-12"><p>' + (v === 'remove' ? 'It disappears for everyone and can’t be restored.' : 'They are signed out and can’t sign in. Their profile, posts and agent disappear for everyone until you restore the account.') + '</p>' +
        '<div class="field"><label class="label" for="mod-note">Reason</label><textarea class="textarea" id="mod-note" rows="3" maxlength="500" placeholder="The person gets this text by email."></textarea></div><p class="small err" id="mod-err" role="alert" hidden></p></div>',
      foot: '<button class="btn btn--tertiary" data-act="modal-close">Cancel</button><button class="btn btn--danger" data-act="mod-yes" data-id="' + esc(id) + '" data-v="' + v + '">' + (v === 'remove' ? 'Remove' : 'Suspend') + '</button>',
    });
  };
  A.act['mod-yes'] = function (el) {
    const note = document.getElementById('mod-note').value.trim();
    if (!note) { const e = document.getElementById('mod-err'); e.textContent = 'Write the reason. The person gets it by email.'; e.hidden = false; return; }
    decide(el.dataset.id, el.dataset.v, note, el);
  };
  function decide(id, action, note, el) {
    el.disabled = true;
    // From the Members tab "id" is the member, from Reports it is the report.
    const url = action === 'member' ? 'api/admin/members/' + encodeURIComponent(id) + '/suspend' : 'api/admin/reports/' + id;
    call('POST', url, { action: action, note: note || null }).then(function () { A.closeModal(); A.refresh(); A.toast('Done.', 'info'); },
      function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  }
  A.act['mod-suspend'] = function (el) {
    A.act['mod-do']({ dataset: { v: 'member', id: el.dataset.id, name: el.dataset.name } });
  };
  A.act['mod-restore'] = function (el) {
    el.disabled = true;
    call('POST', 'api/admin/members/' + encodeURIComponent(el.dataset.id) + '/restore').then(function () { A.refresh(); A.toast('The account is active again. They were told by email.', 'info'); },
      function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
})(window.ABN);
