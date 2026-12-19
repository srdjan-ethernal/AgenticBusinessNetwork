/* Messaging (live mode): #messages and #messages.<memberId>. Anyone can write to anyone and every message arrives.
   When the two don't know each other yet, the recipient's AI assistant also reads it and sorts the conversation into
   Focused, Other or Spam, with a short note why; the owner can move it. The assistant writes in the conversation only
   when the owner lets it, and then it is marked as the assistant. New messages are fetched every few seconds. */
(function (A) {
  const esc = A.esc, I = A.icon;
  const M = (A.Messages = {});
  let list = null;        // conversations, newest first
  let cur = null;         // { id, with, canSend, why, viaAgent, folder, ai, knock, blocked, more, messages }
  let tab = 'focused';    // which folder the list shows
  const drafts = {};
  const call = function (m, u, b) { return A.Live.call(m, u, b); };
  const path = function (id) { return 'api/messages/with/' + encodeURIComponent(id); };
  const prof = function (c) { return c.kind === 'company' ? '#company.' + esc(c.id) : '#in.' + esc(c.id); };

  M.reset = function () { list = null; cur = null; };

  /** "Message" works for everyone: it always arrives, and the recipient's AI assistant sorts it. */
  M.btn = function (id, size, cls) {
    if (!A.live || !A.S.signedIn || id === A.me) return '';
    return '<a class="btn ' + (cls || 'btn--secondary') + (size === 'sm' ? ' btn--sm' : '') + '" href="#messages.' + esc(id) + '">' + I('chat', size === 'sm' ? 'ico-16' : 'ico-20') + 'Message</a>';
  };

  const FOLDERS = [['focused', 'Focused'], ['other', 'Other'], ['spam', 'Spam']];
  const FOLDER = { focused: 'Focused', other: 'Other', spam: 'Spam' };

  function date(iso) { const s = String(iso); return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z'); }
  function stamp(iso) {
    const d = date(iso);
    const t = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    return d.toDateString() === new Date().toDateString() ? t : d.toLocaleDateString([], { day: 'numeric', month: 'short' }) + ' · ' + t;
  }

  // ---------- conversation list ----------
  function inTab(c) { return (c.folder || 'focused') === tab; }
  function tabsHtml() {
    return '<div class="dm-tabs" role="tablist" aria-label="Folders">' + FOLDERS.map(function (f) {
      const n = (list || []).filter(function (c) { return (c.folder || 'focused') === f[0] && c.unread; }).length;
      return '<button class="dm-tab' + (tab === f[0] ? ' is-on' : '') + '" role="tab" aria-selected="' + (tab === f[0]) + '" data-act="dm-tab" data-k="' + f[0] + '">' + f[1] + (n ? ' <span class="dm-tab__n">' + n + '</span>' : '') + '</button>';
    }).join('') + '</div>';
  }
  const EMPTY = {
    focused: 'No conversations yet. Open anyone’s profile and choose “Message”. It always arrives; if you don’t know each other, their AI assistant also reads it.',
    other: 'Nothing here. Your AI assistant puts messages that don’t match what you’re looking for here, so they don’t crowd Focused.',
    spam: 'No spam. Messages that look like spam, or try to trick your AI assistant, land here. Nothing is deleted.',
  };
  function listHtml() {
    if (!list) return '<p class="pad muted small">Loading…</p>';
    const rows = list.filter(inTab);
    if (!rows.length) return '<p class="pad muted small">' + EMPTY[tab] + '</p>';
    return rows.map(function (c) {
      const on = !c.request && cur && cur.id === c.with.id, href = c.request ? '#inbox.' + esc(c.request) : '#messages.' + esc(c.with.id);
      const who = c.mine ? (c.ai ? 'Your AI assistant: ' : 'You: ') : '';
      return '<a class="dm-item' + (on ? ' is-sel' : '') + (c.unread ? ' is-unread' : '') + '" href="' + href + '"' + (on ? ' aria-current="true"' : '') + '>' + A.avatar(c.with, 44) +
        '<span class="grow"><span class="row between" style="gap:8px"><b class="clamp1">' + esc(c.with.name) + '</b><span class="small muted" style="white-space:nowrap">' + A.Posts.when(c.at) + '</span></span>' +
        '<span class="small clamp1 dm-item__t">' + who + esc(c.last) + '</span>' + (c.note ? '<span class="dm-item__a small">' + I('spark', 'ico-16') + '<span class="clamp1">' + esc(c.note) + '</span></span>' : '') + '</span>' + (c.unread ? '<span class="dm-dot"><span class="sr">Unread</span></span>' : '') + '</a>';
    }).join('');
  }
  A.act['dm-tab'] = function (el) { tab = el.dataset.k; paintList(); };
  function paintList() {
    const el = document.getElementById('dm-list'), t = document.getElementById('dm-tabs');
    if (el) el.innerHTML = listHtml();
    if (t) t.innerHTML = tabsHtml();
  }
  function rowOf(id) { return (list || []).filter(function (c) { return c.with.id === id; })[0]; }
  function loadList() {
    return call('GET', 'api/messages').then(function (l) {
      list = l;
      if (A.social) { A.social.messages = l.filter(function (c) { return c.unread; }).length; A.updateBadges(); }
      paintList();
    }, function () { /* signed out or offline: keep what is shown */ });
  }

  // ---------- one conversation ----------
  function nick(w) { return w.kind === 'company' ? w.name : w.name.split(' ')[0]; }
  function bubbles(w) {
    let last = null;
    return cur.messages.map(function (m) {
      const next = last && last.mine === m.mine && last.ai === m.ai && date(m.at) - date(last.at) < 5 * 60000;
      last = m;
      const who = m.ai ? '<div class="dm__who">' + I('spark', 'ico-16') + (m.mine ? 'Your AI assistant' : esc(nick(w)) + '’s AI assistant') + '</div>' : '';
      return '<div class="dm' + (m.mine ? ' dm--me' : '') + (m.ai ? ' dm--agent' : '') + (next ? ' dm--next' : '') + '">' + (next ? '' : who) + '<div class="dm__t">' + A.Posts.rich(m.text) + '</div><div class="dm__at">' + stamp(m.at) + '</div></div>';
    }).join('');
  }
  /** What my AI assistant made of a conversation with someone I don't know yet, and what I can do about it. */
  function aiHtml(a, w) {
    const n = nick(w), others = FOLDERS.filter(function (f) { return f[0] !== cur.folder; });
    if (a.reading) return '<div class="dm-ai">' + I('spark', 'ico-20') + '<div class="grow small"><b>Your AI assistant is reading this…</b></div></div>';
    return '<div class="dm-ai"><div class="row-top">' + I('spark', 'ico-20') + '<div class="grow stack-4"><div class="row wrap" style="gap:6px"><b>Your AI assistant</b><span class="ct-st ct-st--' + (cur.folder === 'focused' ? 'high' : cur.folder === 'spam' ? 'muted' : 'accent') + '">' + FOLDER[cur.folder] + (cur.mineFolder ? ' · moved by you' : '') + '</span></div>' +
        '<span class="small">' + esc(a.note) + '</span>' + (a.nextStep ? '<span class="small muted"><b>Suggested:</b> ' + esc(a.nextStep) + '</span>' : '') + '</div></div>' +
      (cur.folder === 'spam' ? '' : '<div class="row wrap" style="gap:6px">' + (a.draft ? '<button class="btn btn--secondary btn--sm" data-act="dm-quick" data-k="draft">' + I('spark', 'ico-16') + 'Use suggested reply</button>' : '') +
        '<button class="btn btn--tertiary btn--sm" data-act="dm-quick" data-k="yes">Interested</button><button class="btn btn--tertiary btn--sm" data-act="dm-quick" data-k="no">Not right now</button></div>') +
      '<div class="row wrap small muted" style="gap:6px">Move to' + others.map(function (f) { return '<button class="btn btn--tertiary btn--sm" data-act="dm-move" data-k="' + f[0] + '">' + f[1] + '</button>'; }).join('') +
        (cur.mineFolder ? '<button class="btn btn--tertiary btn--sm" data-act="dm-move" data-k="">Let my assistant sort it</button>' : '') +
        (a.intentId ? '<a class="link" href="#inbox.' + esc(a.intentId) + '" style="margin-left:auto">What your assistant found</a>' : '') + '</div>' +
      (cur.folder === 'focused' ? '' : '<p class="small muted" style="margin:0">' + esc(n) + ' doesn’t see where you keep this.</p>') + '</div>';
  }
  const QUICK = {
    yes: function (n) { return 'Hi ' + n + ', thanks for reaching out. This is interesting. Tell me more?'; },
    no: function (n) { return 'Hi ' + n + ', thanks for your message. It isn’t a fit for me right now, but I appreciate you reaching out.'; },
  };
  A.act['dm-quick'] = function (el) {
    const t = document.getElementById('dm-text');
    if (!t || !cur || !cur.with) return;
    t.value = el.dataset.k === 'draft' ? cur.ai.draft : QUICK[el.dataset.k](nick(cur.with));
    drafts[cur.id] = t.value; grow(t); t.focus();
  };
  A.act['dm-move'] = function (el) {
    const id = cur && cur.id, folder = el.dataset.k || null;
    el.disabled = true;
    call('POST', path(id) + '/folder', { folder: folder }).then(function (r) {
      A.social.messages = r.unread; A.updateBadges();
      A.toast(folder ? 'Moved to ' + FOLDER[folder] + '.' : 'Your AI assistant sorts it again.');
      loadList();
      if (cur && cur.id === id) open(id);
    }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };

  function threadHtml() {
    if (!cur) return '<div class="dm-empty muted">' + I('chat') + '<p>Choose a conversation.</p></div>';
    if (cur.error) return '<div class="dm-empty muted"><p>' + esc(cur.error) + '</p></div>';
    if (!cur.with) return '<div class="dm-empty muted"><p>Loading…</p></div>';
    const w = cur.with, n = esc(nick(w));
    const head = '<div class="dm-hd"><a class="iconbtn back-sm" href="#messages" aria-label="All conversations">' + I('left', 'ico-20') + '</a><a href="' + prof(w) + '" aria-label="' + esc(w.name) + '">' + A.avatar(w, 40) + '</a><div class="grow"><a class="b" href="' + prof(w) + '" style="color:var(--fg)">' + esc(w.name) + '</a><div class="small muted clamp1">' + esc(w.headline) + '</div></div>' +
      (A.ui.memberMenu ? A.ui.memberMenu(w) : '') + '</div>';
    const knock = cur.knock ? '<a class="dm-knock small" href="#inbox.' + esc(cur.knock.id) + '">' + I('spark', 'ico-16') + '<span>' + (cur.knock.mine ? 'Your request' : n + '’s request') + ': ' + esc(cur.knock.objective) + '</span></a>' : '';
    // The sender, writing to someone new: it arrives, and their assistant reads it too.
    const intro = cur.viaAgent && !cur.ai
      ? (cur.messages.length ? '<div class="dm-note small">' + I('spark', 'ico-16') + '<span>' + n + ' gets your messages. ' + n + '’s AI assistant reads them too and may answer for them. You can send up to three until ' + n + ' answers.</span></div>'
        : '<div class="dm-intro">' + I('chat') + '<b>Your message goes straight to ' + n + '</b><p class="small muted">You aren’t connected yet, so ' + n + '’s AI assistant reads it too: it sorts it for ' + n + ' and may answer on their behalf. Say who you are and what you’d like.' + (A.Live.aiShares ? ' It uses Google’s free AI plan, so leave out anything confidential.' : '') + '</p></div>')
      : '';
    const body = '<div class="dm-log" id="dm-log" role="log" aria-live="polite" aria-label="Messages with ' + esc(w.name) + '">' +
      (cur.ai ? aiHtml(cur.ai, w) : '') +
      (cur.more ? '<button class="btn btn--tertiary btn--sm" data-act="dm-older" style="align-self:center">Show earlier messages</button>' : '') + knock +
      (cur.messages.length ? bubbles(w) : '') + intro +
      (cur.messages.length || intro || !cur.canSend ? '' : '<p class="small muted" style="margin:auto;text-align:center">Say hello to ' + n + '.</p>') + '</div>';
    const fresh = cur.viaAgent && !cur.messages.some(function (m) { return m.mine; });
    const foot = cur.canSend
      ? (fresh ? '<label class="check small dm-promo" for="dm-promo"><input type="checkbox" id="dm-promo"' + (cur.promo ? ' checked' : '') + ' data-ch="dm-promo">This is an offer or advertising</label>' : '') +
        '<form class="dm-send" data-sub="dm-send"><label class="sr" for="dm-text">Message</label><textarea class="textarea" id="dm-text" rows="1" maxlength="4000" placeholder="Write a message…" data-in="dm-draft">' + esc(drafts[cur.id] || '') + '</textarea><button class="btn btn--primary dm-go" type="submit">' + I('send', 'ico-20') + '<span class="sr">Send</span></button></form>'
      : !cur.why ? ''
      : '<div class="dm-why"><span class="small muted grow">' + esc(cur.why) + '</span>' + (cur.blocked ? '<button class="btn btn--secondary btn--sm" data-act="unblock" data-id="' + esc(w.id) + '">Unblock</button>' : '') + '</div>';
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
      if ((cur.folder || 'focused') !== tab) { tab = cur.folder || 'focused'; paintList(); }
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

  // Everything about a thread except its messages.
  function take(t) { ['canSend', 'why', 'blocked', 'viaAgent', 'folder', 'mineFolder', 'ai', 'knock'].forEach(function (k) { cur[k] = t[k]; }); }
  function state() { return JSON.stringify([cur.canSend, cur.why, cur.blocked, cur.viaAgent, cur.folder, cur.mineFolder, cur.ai]); }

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
      const before = state();
      take(t);
      const changed = before !== state();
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

  A.chg['dm-promo'] = function (el) { if (cur) cur.promo = el.checked; };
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
    call('POST', path(id), { text: text, promotional: !!document.getElementById('dm-promo') && !!cur.promo }).then(function () {
      delete drafts[id];
      loadList();
      // Fetch from the last message we had: theirs may have crossed ours, and the limit on unanswered
      // messages may have been reached.
      return call('GET', path(id) + '?after=' + after).then(function (x) {
        if (!cur || cur.id !== id) return;
        merge(x.messages); take(x); paintThread();
        // Their assistant may answer at once.
        if (cur.viaAgent) { clearTimeout(timer); timer = setTimeout(poll, 1500); }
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
      if (!A.live) return '<div class="page"><div class="card pad-24 stack-12"><h1 class="t20">Messaging</h1><p class="muted">Messages work on the live network. In this demo, see how an AI assistant sorts what arrives in <a class="link" href="#inbox">the sorted inbox</a>.</p></div></div>';
      if (!arg) cur = null; else if (!cur || cur.id !== arg) cur = { id: arg, messages: [] };
      return '<div class="page"><div class="card card--clip dm-wrap' + (arg ? ' has-sel' : '') + '"><div class="dm-side"><div class="dm-side__h"><h1 class="t20">Messaging</h1><div id="dm-tabs">' + tabsHtml() + '</div></div><div id="dm-list">' + listHtml() + '</div></div><section class="dm-thread" id="dm-thread" aria-label="Conversation">' + threadHtml() + '</section></div></div>';
    },
    mount: function (arg) {
      if (!A.live) return;
      fit();
      loadList().then(function () {
        // Wide screens open the newest conversation instead of an empty pane.
        const first = list && list.filter(function (c) { return inTab(c) && !c.request; })[0];
        if (!arg && first && window.innerWidth > 800 && A.cur === 'messages') A.go('messages.' + first.with.id);
      });
      if (arg) open(arg);
      A.Live.bootstrap().then(function () { A.updateBadges(); paintList(); }, function () { /* keep what is shown */ });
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
