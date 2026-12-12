/* Direct messages (live mode): #messages and #messages.<memberId>. Connections write to each other; everyone
   else knocks first, and an answered Knock continues here. New messages are fetched every few seconds. */
(function (A) {
  const esc = A.esc, I = A.icon;
  const M = (A.Messages = {});
  let list = null;        // conversations, newest first
  let cur = null;         // { id, with, canSend, why, knock, blocked, more, messages }
  const drafts = {};
  const call = function (m, u, b) { return A.Live.call(m, u, b); };
  const path = function (id) { return 'api/messages/with/' + encodeURIComponent(id); };
  const prof = function (c) { return c.kind === 'company' ? '#company.' + esc(c.id) : '#in.' + esc(c.id); };

  M.reset = function () { list = null; cur = null; };

  /** "Message" where it makes sense: connections, and company pages (which people who follow them can write to). */
  M.btn = function (id, size) {
    if (!A.live || !A.S.signedIn || id === A.me) return '';
    return '<a class="btn btn--secondary' + (size === 'sm' ? ' btn--sm' : '') + '" href="#messages.' + esc(id) + '">' + I('chat', size === 'sm' ? 'ico-16' : 'ico-20') + 'Message</a>';
  };

  function date(iso) { const s = String(iso); return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z'); }
  function stamp(iso) {
    const d = date(iso);
    const t = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    return d.toDateString() === new Date().toDateString() ? t : d.toLocaleDateString([], { day: 'numeric', month: 'short' }) + ' · ' + t;
  }

  // ---------- conversation list ----------
  function listHtml() {
    if (!list) return '<p class="pad muted small">Loading…</p>';
    if (!list.length) return '<p class="pad muted small">No conversations yet. Open a connection’s profile and choose “Message”. When you answer a Knock, the conversation continues here too.</p>';
    return list.map(function (c) {
      const on = cur && cur.id === c.with.id;
      return '<a class="dm-item' + (on ? ' is-sel' : '') + (c.unread ? ' is-unread' : '') + '" href="#messages.' + esc(c.with.id) + '"' + (on ? ' aria-current="true"' : '') + '>' + A.avatar(c.with, 44) +
        '<span class="grow"><span class="row between" style="gap:8px"><b class="clamp1">' + esc(c.with.name) + '</b><span class="small muted" style="white-space:nowrap">' + A.Posts.when(c.at) + '</span></span>' +
        '<span class="small clamp1 dm-item__t">' + (c.mine ? 'You: ' : '') + esc(c.last) + '</span></span>' + (c.unread ? '<span class="dm-dot"><span class="sr">Unread</span></span>' : '') + '</a>';
    }).join('');
  }
  function paintList() { const el = document.getElementById('dm-list'); if (el) el.innerHTML = listHtml(); }
  function rowOf(id) { return (list || []).filter(function (c) { return c.with.id === id; })[0]; }
  function loadList() {
    return call('GET', 'api/messages').then(function (l) {
      list = l;
      if (A.social) { A.social.messages = l.filter(function (c) { return c.unread; }).length; A.updateBadges(); }
      paintList();
    }, function () { /* signed out or offline: keep what is shown */ });
  }

  // ---------- one conversation ----------
  function bubbles() {
    let last = null;
    return cur.messages.map(function (m) {
      const next = last && last.mine === m.mine && date(m.at) - date(last.at) < 5 * 60000;
      last = m;
      return '<div class="dm' + (m.mine ? ' dm--me' : '') + (next ? ' dm--next' : '') + '"><div class="dm__t">' + A.Posts.rich(m.text) + '</div><div class="dm__at">' + stamp(m.at) + '</div></div>';
    }).join('');
  }
  function threadHtml() {
    if (!cur) return '<div class="dm-empty muted">' + I('chat') + '<p>Choose a conversation.</p></div>';
    if (cur.error) return '<div class="dm-empty muted"><p>' + esc(cur.error) + '</p></div>';
    if (!cur.with) return '<div class="dm-empty muted"><p>Loading…</p></div>';
    const w = cur.with;
    const head = '<div class="dm-hd"><a class="iconbtn back-sm" href="#messages" aria-label="All conversations">' + I('left', 'ico-20') + '</a><a href="' + prof(w) + '" aria-label="' + esc(w.name) + '">' + A.avatar(w, 40) + '</a><div class="grow"><a class="b" href="' + prof(w) + '" style="color:var(--fg)">' + esc(w.name) + '</a><div class="small muted clamp1">' + esc(w.headline) + '</div></div>' +
      (A.ui.memberMenu ? A.ui.memberMenu(w) : '') + '</div>';
    const knock = cur.knock ? '<a class="dm-knock small" href="#inbox.' + esc(cur.knock.id) + '">' + I('spark', 'ico-16') + '<span>' + (cur.knock.mine ? 'You knocked' : esc(w.name.split(' ')[0]) + ' knocked') + ': ' + esc(cur.knock.objective) + '</span></a>' : '';
    const body = '<div class="dm-log" id="dm-log" role="log" aria-live="polite" aria-label="Messages with ' + esc(w.name) + '">' +
      (cur.more ? '<button class="btn btn--tertiary btn--sm" data-act="dm-older" style="align-self:center">Show earlier messages</button>' : '') + knock +
      (cur.messages.length ? bubbles() : cur.canSend ? '<p class="small muted" style="margin:auto;text-align:center">Say hello to ' + esc(w.kind === 'company' ? w.name : w.name.split(' ')[0]) + '.</p>' : '') + '</div>';
    const foot = cur.canSend
      ? '<form class="dm-send" data-sub="dm-send"><label class="sr" for="dm-text">Message</label><textarea class="textarea" id="dm-text" rows="1" maxlength="4000" placeholder="Write a message…" data-in="dm-draft">' + esc(drafts[cur.id] || '') + '</textarea><button class="btn btn--primary" type="submit">' + I('send', 'ico-20') + '<span class="sr">Send</span></button></form>'
      : '<div class="dm-why"><span class="small muted grow">' + esc(cur.why) + '</span>' + (cur.blocked ? '<button class="btn btn--secondary btn--sm" data-act="unblock" data-id="' + esc(w.id) + '">Unblock</button>'
          : cur.messages.length ? '' : '<a class="btn btn--primary btn--sm" href="#send.' + esc(w.id) + '">' + I('spark', 'ico-16') + 'Knock</a>') + '</div>';
    return head + body + foot;
  }
  function paintThread(toEnd) {
    const el = document.getElementById('dm-thread');
    if (!el) return;
    const had = document.activeElement && document.activeElement.id === 'dm-text';
    el.innerHTML = threadHtml();
    const log = document.getElementById('dm-log'), t = document.getElementById('dm-text');
    if (log && toEnd !== false) log.scrollTop = log.scrollHeight;
    if (t) { grow(t); if (had || window.innerWidth > 800) t.focus({ preventScroll: true }); }
  }
  function grow(t) { t.style.height = 'auto'; t.style.height = Math.min(160, t.scrollHeight + 2) + 'px'; }

  function open(id) {
    cur = { id: id, messages: [] };
    paintThread();
    call('GET', path(id)).then(function (t) {
      if (!cur || cur.id !== id) return;
      cur = Object.assign({ id: id }, t);
      paintThread();
      markRead(id);
    }, function (e) { if (cur && cur.id === id) { cur = { id: id, error: e.message, messages: [] }; paintThread(); } });
  }
  M.reopen = function () { if (cur && A.route && A.route.name === 'messages') open(cur.id); };
  function markRead(id) {
    const row = rowOf(id);
    if (row && !row.unread) return;
    call('POST', path(id) + '/read').then(function (r) {
      if (row) row.unread = false;
      A.social.messages = r.unread; A.updateBadges(); paintList();
    }, function () { /* next poll */ });
  }
  function lastId() { return cur && cur.messages.length ? cur.messages[cur.messages.length - 1].id : 0; }
  function merge(items) {
    const seen = {};
    cur.messages.forEach(function (m) { seen[m.id] = 1; });
    const fresh = items.filter(function (m) { return !seen[m.id]; });
    cur.messages = cur.messages.concat(fresh).sort(function (a, b) { return a.id - b.id; });
    return fresh;
  }

  // While the page is open and visible: new messages every 5 seconds.
  let timer = null;
  function poll() {
    clearTimeout(timer);
    if (!A.live || !A.S.signedIn || !A.route || A.route.name !== 'messages') return;
    timer = setTimeout(poll, 5000);
    if (document.visibilityState !== 'visible') return;
    loadList();
    if (!cur || !cur.with) return;
    const id = cur.id;
    call('GET', path(id) + '?after=' + lastId()).then(function (t) {
      if (!cur || cur.id !== id) return;
      const changed = cur.canSend !== t.canSend || cur.why !== t.why;
      cur.canSend = t.canSend; cur.why = t.why; cur.blocked = t.blocked;
      const fresh = merge(t.messages);
      if (!fresh.length && !changed) return;
      const log = document.getElementById('dm-log'), atEnd = !log || log.scrollHeight - log.scrollTop - log.clientHeight < 80;
      const y = log ? log.scrollTop : 0;
      paintThread(atEnd);
      const now = document.getElementById('dm-log');
      if (!atEnd && now) now.scrollTop = y;
      if (fresh.some(function (m) { return !m.mine; })) { const row = rowOf(id); if (row) row.unread = true; markRead(id); }
    }, function () { /* offline: try again */ });
  }

  A.inp['dm-draft'] = function (el) { if (cur) drafts[cur.id] = el.value; grow(el); };
  document.addEventListener('keydown', function (e) {
    if (e.target.id !== 'dm-text' || e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
    e.preventDefault();
    A.sub['dm-send'](e.target.form);
  });
  A.sub['dm-send'] = function (f) {
    const t = f.querySelector('textarea'), id = cur.id, text = t.value.trim(), btn = f.querySelector('button');
    if (!text || btn.disabled) return;
    btn.disabled = true;
    const after = lastId();
    call('POST', path(id), { text: text }).then(function () {
      delete drafts[id];
      loadList();
      // Fetch from the last message we had: theirs may have crossed ours, and the limit on unanswered
      // messages may have been reached.
      return call('GET', path(id) + '?after=' + after).then(function (x) {
        if (!cur || cur.id !== id) return;
        merge(x.messages); cur.canSend = x.canSend; cur.why = x.why; paintThread();
      });
    }).catch(function (e) { btn.disabled = false; A.toast(esc(e.message), 'warn'); });
  };
  A.act['dm-older'] = function (el) {
    const id = cur.id;
    el.disabled = true;
    call('GET', path(id) + '?before=' + cur.messages[0].id).then(function (t) {
      if (!cur || cur.id !== id) return;
      const from = document.getElementById('dm-log').scrollHeight;
      cur.more = t.more; merge(t.messages);
      paintThread(false);
      const now = document.getElementById('dm-log'); now.scrollTop = now.scrollHeight - from;
    }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };

  // The window is as tall as the screen allows; the banners above it vary.
  function fit() {
    const w = document.querySelector('.dm-wrap');
    if (!w) return;
    const top = w.getBoundingClientRect().top + window.scrollY, nav = document.querySelector('.mnav');
    w.style.height = Math.max(360, window.innerHeight - top - (nav ? nav.offsetHeight : 0) - 16) + 'px';
  }
  window.addEventListener('resize', fit);

  A.view('messages', {
    render: function (arg) {
      if (!A.live) return '<div class="page"><div class="card pad-24 stack-12"><h1 class="t20">Messages</h1><p class="muted">Messages work on the live network. This demo has no real people to write to.</p></div></div>';
      if (!arg) cur = null; else if (!cur || cur.id !== arg) cur = { id: arg, messages: [] };
      return '<div class="page"><div class="card card--clip dm-wrap' + (arg ? ' has-sel' : '') + '"><div class="dm-side"><div class="dm-side__h"><h1 class="t20">Messages</h1></div><div id="dm-list">' + listHtml() + '</div></div><section class="dm-thread" id="dm-thread" aria-label="Conversation">' + threadHtml() + '</section></div></div>';
    },
    mount: function (arg) {
      if (!A.live) return;
      fit();
      loadList().then(function () {
        // Wide screens open the newest conversation instead of an empty pane.
        if (!arg && list && list.length && window.innerWidth > 800 && A.cur === 'messages') A.go('messages.' + list[0].with.id);
      });
      if (arg) open(arg);
      clearTimeout(timer);
      timer = setTimeout(poll, 5000);
    },
  });

  // ---------- "turn these emails off" ----------
  A.view('messages-off', {
    lo: true,
    render: function (token) {
      if (!A.live) return '<div class="auth"><div class="card auth__card"><h1>Message emails</h1><p class="muted">This link works on the live network, not in the demo.</p></div></div>';
      return '<div class="auth"><div class="card auth__card" id="mo-card"><h1>Stop emails about messages?</h1><p class="muted">You still get your messages on Knockero, just without an email when they stay unread. You can turn it back on under Account and email.</p><button class="btn btn--primary btn--block" data-act="messages-off" data-t="' + esc(token) + '">Turn these emails off</button></div></div>';
    },
  });
  A.act['messages-off'] = async function (el) {
    const c = document.getElementById('mo-card');
    try { await call('POST', 'api/messages-off', { token: el.dataset.t }); c.innerHTML = '<h1>Emails off</h1><p class="muted">You won’t get emails about unread messages any more.</p><a class="btn btn--secondary btn--block" href="#welcome">OK</a>'; }
    catch (e) { c.innerHTML = '<h1>Message emails</h1><p class="muted">That link isn’t valid any more.</p>'; }
  };
})(window.ABN);
