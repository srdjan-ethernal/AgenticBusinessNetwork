/* Direct messages (live mode): #messages and #messages.<memberId>. Anyone can write to anyone. Between connections
   a message arrives at once; otherwise the recipient's agent reads it first, and the sender talks to the agent here
   until it passes the message on. New messages are fetched every few seconds. */
(function (A) {
  const esc = A.esc, I = A.icon;
  const M = (A.Messages = {});
  let list = null;        // conversations, newest first
  let cur = null;         // { id, with, canSend, why, viaAgent, agent, request, knock, blocked, more, messages }
  const drafts = {};
  const call = function (m, u, b) { return A.Live.call(m, u, b); };
  const path = function (id) { return 'api/messages/with/' + encodeURIComponent(id); };
  const prof = function (c) { return c.kind === 'company' ? '#company.' + esc(c.id) : '#in.' + esc(c.id); };

  M.reset = function () { list = null; cur = null; };

  /** "Message" works for everyone: the recipient's agent decides when the two don't know each other. */
  M.btn = function (id, size, cls) {
    if (!A.live || !A.S.signedIn || id === A.me) return '';
    return '<a class="btn ' + (cls || 'btn--secondary') + (size === 'sm' ? ' btn--sm' : '') + '" href="#messages.' + esc(id) + '">' + I('chat', size === 'sm' ? 'ico-16' : 'ico-20') + 'Message</a>';
  };

  // What the list says about a message that is still with somebody's agent.
  const WITH_AGENT = { in_review: 'Their AI agent is reading it', qualifying: 'Their AI agent has a question', queued_for_digest: 'Waiting for them', declined: 'Declined', closed: 'Closed', rejected: 'Not delivered' };

  function date(iso) { const s = String(iso); return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : s + 'Z'); }
  function stamp(iso) {
    const d = date(iso);
    const t = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    return d.toDateString() === new Date().toDateString() ? t : d.toLocaleDateString([], { day: 'numeric', month: 'short' }) + ' · ' + t;
  }

  // ---------- conversation list ----------
  /** Messages from people I don't know yet that my agent kept for me. */
  function requests() {
    return A.Engine.inbox().filter(function (r) { return r.it.viaMessage && !r.it.agentPending && (!r.decision || !r.decision.status || r.decision.status === 'held') && (r.lane === 'high' || r.lane === 'medium'); });
  }
  function requestsHtml() {
    const rs = requests();
    if (!rs.length) return '';
    return '<div class="dm-side__s">Kept for you by your agent (' + rs.length + ')</div>' + rs.map(function (r) {
      const id = r.it.from, on = cur && cur.id === id;
      return '<a class="dm-item' + (on ? ' is-sel' : '') + '" href="#messages.' + esc(id) + '"' + (on ? ' aria-current="true"' : '') + '>' + A.avatar(r.p, 44) + '<span class="grow"><b class="clamp1" style="display:block">' + esc(r.p.name) + '</b><span class="small clamp1 dm-item__t">' + esc(r.it.text) + '</span></span></a>';
    }).join('') + (list && list.length ? '<div class="dm-side__s">Conversations</div>' : '');
  }
  function listHtml() {
    if (!list) return '<p class="pad muted small">Loading…</p>';
    return requestsHtml() + convHtml();
  }
  function convHtml() {
    if (!list.length && requests().length) return '';
    if (!list.length) return '<p class="pad muted small">No conversations yet. Open anyone’s profile and choose “Message”. If you don’t know each other, their AI agent reads it first.</p>';
    return list.map(function (c) {
      const on = cur && cur.id === c.with.id;
      return '<a class="dm-item' + (on ? ' is-sel' : '') + (c.unread ? ' is-unread' : '') + '" href="#messages.' + esc(c.with.id) + '"' + (on ? ' aria-current="true"' : '') + '>' + A.avatar(c.with, 44) +
        '<span class="grow"><span class="row between" style="gap:8px"><b class="clamp1">' + esc(c.with.name) + '</b><span class="small muted" style="white-space:nowrap">' + A.Posts.when(c.at) + '</span></span>' +
        '<span class="small clamp1 dm-item__t">' + (c.mine ? 'You: ' : '') + esc(c.last) + '</span>' + (c.agent ? '<span class="dm-item__a small' + (c.agent === 'qualifying' ? ' is-ask' : '') + '">' + I('spark', 'ico-16') + esc(WITH_AGENT[c.agent] || 'With their agent') + '</span>' : '') + '</span>' + (c.unread ? '<span class="dm-dot"><span class="sr">Unread</span></span>' : '') + '</a>';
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
  function nick(w) { return w.kind === 'company' ? w.name : w.name.split(' ')[0]; }
  function bubble(mine, text, at, who) {
    return '<div class="dm' + (mine ? ' dm--me' : ' dm--agent') + '">' + (who ? '<div class="dm__who">' + I('spark', 'ico-16') + esc(who) + '</div>' : '') +
      '<div class="dm__t">' + A.Posts.rich(text) + '</div><div class="dm__at">' + stamp(at) + '</div></div>';
  }
  /** My message while it is with their agent: what I wrote, what the agent asked, and where it stands. */
  function agentHtml(a, w) {
    const n = esc(nick(w)), agent = nick(w) + '’s AI agent';
    const note = {
      in_review: I('clock', 'ico-16') + '<span>' + esc(agent) + ' is reading your message.</span>',
      queued_for_digest: I('clock', 'ico-16') + '<span>' + esc(agent) + ' kept your message for ' + n + ' to decide. The answer will appear here.</span>',
      qualifying: I('info', 'ico-16') + '<span>Answer below. ' + n + ' sees your message when the agent passes it on.</span>',
      declined: I('info', 'ico-16') + '<span>' + n + ' didn’t get this message. You can write again if something changes.</span>',
      rejected: I('warn', 'ico-16') + '<span>This message was not delivered.</span>',
    }[a.status] || '';
    return bubble(true, a.text, a.at) + '<div class="dm-note small">' + I('spark', 'ico-16') + '<span>' + esc(a.notice || agent + ' answers here until ' + nick(w) + ' does.') + '</span></div>' + a.turns.map(function (t) { return bubble(t.mine, t.text, t.at, t.mine ? '' : agent); }).join('') +
      (note ? '<div class="dm-note small">' + note + '</div>' : '');
  }
  /** Something they sent that waits for my decision. Writing back accepts it. */
  function requestHtml(r, w) {
    const n = esc(nick(w));
    return (r.viaMessage ? bubble(false, r.text, r.at).replace('dm--agent', '') : '') +
      '<div class="dm-req"><div class="row-top">' + I('spark', 'ico-20') + '<div class="grow stack-4"><b>' + (r.viaMessage ? n + ' isn’t in your network yet' : n + ' knocked: ' + esc(r.objective)) + '</b><span class="small muted">' +
        esc(r.why || 'Your agent kept this for you to decide.') + ' Writing back accepts it. ' + n + ' doesn’t see that you opened it.</span></div></div>' +
      '<div class="row wrap">' + (r.viaMessage ? '<button class="btn btn--primary btn--sm" data-act="dm-decide" data-v="accept" data-id="' + esc(r.id) + '">Accept</button>' : '') +
        '<button class="btn btn--secondary btn--sm" data-act="dm-decide" data-v="decline" data-id="' + esc(r.id) + '">Decline</button><a class="btn btn--tertiary btn--sm" href="#inbox.' + esc(r.id) + '">See what your agent found</a></div></div>';
  }
  A.act['dm-decide'] = function (el) {
    const id = cur && cur.id, accept = el.dataset.v === 'accept';
    el.disabled = true;
    A.Live.intent(el.dataset.id, 'action', { action: el.dataset.v }).then(function () {
      A.updateBadges();
      A.toast(accept ? 'Accepted. You can now write to each other.' : 'Declined. They get a polite answer from your agent.', accept ? '' : 'info');
      loadList();
      if (cur && cur.id === id) open(id);
    }, function (e) { el.disabled = false; A.toast(esc(e.message), 'warn'); });
  };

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
      (cur.messages.length ? bubbles() : '') + (cur.agent ? agentHtml(cur.agent, w) : '') + (cur.request ? requestHtml(cur.request, w) : '') +
      (cur.messages.length || cur.agent || cur.request || !cur.canSend ? '' : cur.viaAgent
        ? '<div class="dm-intro">' + I('spark') + '<b>' + esc(nick(w)) + '’s AI agent reads this first</b><p class="small muted">You aren’t connected yet, so an AI answers here before ' + esc(nick(w)) + ' does. Say who you are and what you want: the agent passes it on, asks you something, or tells you why not.' + (A.Live.aiShares ? ' It uses Google’s free AI plan, so leave out anything confidential.' : '') + '</p><a class="link small" href="#a.' + esc(w.id) + '">What ' + esc(nick(w)) + '’s agent accepts</a></div>'
        : '<p class="small muted" style="margin:auto;text-align:center">Say hello to ' + esc(nick(w)) + '.</p>') + '</div>';
    const asks = cur.agent && cur.agent.asks;
    const fresh = cur.viaAgent && !cur.request && !asks && (!cur.agent || cur.agent.status === 'declined');
    const foot = cur.canSend
      ? (fresh ? '<label class="check small dm-promo" for="dm-promo"><input type="checkbox" id="dm-promo"' + (cur.promo ? ' checked' : '') + ' data-ch="dm-promo">This is an offer or advertising</label>' : '') +
        '<form class="dm-send" data-sub="dm-send"><label class="sr" for="dm-text">Message</label><textarea class="textarea" id="dm-text" rows="1" maxlength="4000" placeholder="' + (asks ? 'Answer the agent…' : 'Write a message…') + '" data-in="dm-draft">' + esc(drafts[cur.id] || '') + '</textarea><button class="btn btn--primary dm-go" type="submit">' + I('send', 'ico-20') + '<span class="sr">Send</span></button></form>'
      : !cur.why ? ''
      : '<div class="dm-why"><span class="small muted grow">' + esc(cur.why) + '</span>' + (cur.blocked ? '<button class="btn btn--secondary btn--sm" data-act="unblock" data-id="' + esc(w.id) + '">Unblock</button>'
          : '') + '</div>';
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

  // Everything about a thread except its messages.
  function take(t) { ['canSend', 'why', 'blocked', 'viaAgent', 'agent', 'request', 'knock'].forEach(function (k) { cur[k] = t[k]; }); }
  function state() { return JSON.stringify([cur.canSend, cur.why, cur.blocked, cur.viaAgent, cur.agent, cur.request]); }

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
        if (x.agent && x.agent.status === 'in_review') { clearTimeout(timer); timer = setTimeout(poll, 1500); }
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
